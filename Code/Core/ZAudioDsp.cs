using Sandbox.Audio;
using Sandbox.Movement;

namespace ZCity;

/// <summary>
/// Per-frame local audio DSP, tinnitus soundfade ducking, underwater/unconscious/deafened low-pass,
/// MSA Sordin active headset EQ, walkie-talkie Voice mixer bandpass, and run/fall wind loops
/// (cl_main.lua:411-435, cl_screeneffects.lua:124-168 & 569-589, cl_utility.lua:778-902).
/// Uses Sandbox.Audio LowPassProcessor / HighPassProcessor on the Game (and Voice) mixers and always
/// restores clean defaults on Dispose() so stopping play mode never leaves the editor muffled.
/// </summary>
public sealed class ZAudioDsp : GameObjectSystem<ZAudioDsp>
{
	private static float _radioVoiceUntil;
	private static float _pendingBlastShock;
	private static Vector3 _lastBlastPunchPos;
	private static float _lastBlastPunchTime = -10f;

	private static readonly float[] BrainHemThresholds = [ 0.06f, 0.10f, 0.15f, 0.22f, 0.27f ];

	private LowPassProcessor _lowPass;
	private HighPassProcessor _highPass;
	private Mixer _attachedMixer;
	private LowPassProcessor _voiceLowPass;
	private HighPassProcessor _voiceHighPass;
	private Mixer _voiceMixer;
	private float _soundFade = 1f;
	private float _tinnitusSoundFactor;
	private float _blastConcussion;
	private bool _wasAlive;
	private float _deathFadeUntil;
	private float _runWindVol;
	private float _fallStaticVol;
	private SoundHandle _runWindHandle;
	private SoundHandle _fallStaticHandle;
	private SoundHandle _painBeatHandle;
	private float _painLerp;
	private SoundHandle _brainHemHandle;
	private int _brainHemStage;
	private SoundHandle _assimHandle;
	private float _assimLerp;
	private SoundHandle _gasMaskBreathHandle;
	private float _gasMaskBreathWaitSince;
	private bool _spatialConfigured;
	private bool _preloadedSensory;
	private float _nextFallShake;
	private float _nextWaterProbe;
	private bool _cachedCamUnderwater;

	public ZAudioDsp( Scene scene ) : base( scene )
	{
		_radioVoiceUntil = 0f;
		_pendingBlastShock = 0f;
		_lastBlastPunchTime = -10f;
		_lastBlastPunchPos = Vector3.Zero;
		Listen( Stage.FinishUpdate, 30, Tick, "ZAudioDsp.Tick" );
	}

	/// <summary>
	/// Visceral explosion shockwave audio punch + momentary blast-pressure concussion DSP
	/// (BUG 4 overhaul: immediate sub-bass chest-thump transient + pressure vacuum low-pass recovery + music panic).
	/// </summary>
	public static void TriggerExplosionAudioPunch( Vector3 blastPos, float radius = 450f, float intensity = 1f, bool underwater = false )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !float.IsFinite( blastPos.x ) || !float.IsFinite( blastPos.y ) || !float.IsFinite( blastPos.z ) ) return;
		if ( !float.IsFinite( radius ) || radius <= 10f ) radius = 450f;
		if ( !float.IsFinite( intensity ) || intensity <= 0.01f ) intensity = 1f;
		intensity = Math.Clamp( intensity, 0.35f, 1.6f );

		// 50ms per-origin dedup guard so fallback ZMath.PlaySound3D(ZSounds.Explosion) never double-fires on the same blast (#450 #4)
		float now = Time.Now;
		float dtLast = now - _lastBlastPunchTime;
		if ( dtLast >= 0f && dtLast < 0.05f && _lastBlastPunchPos.DistanceSquared( blastPos ) < 64f * 64f )
			return;
		_lastBlastPunchTime = now;
		_lastBlastPunchPos = blastPos;

		Vector3 listenerPos;
		var scene = Game.ActiveScene;
		if ( scene.IsValid() && scene.Camera.IsValid() )
			listenerPos = scene.Camera.WorldPosition;
		else if ( ZPlayer.Local.IsValid() )
			listenerPos = ZPlayer.Local.GetEyeTransform().Position;
		else
			return;

		float dist = listenerPos.Distance( blastPos );
		float shockRadius = MathF.Max( radius * 3.0f, 950f );
		float prox = Math.Clamp( 1f - dist / shockRadius, 0f, 1f );
		float shock = Math.Clamp( prox * intensity, 0f, 1f );

		if ( shock > 0.04f )
		{
			if ( shock > _pendingBlastShock ) _pendingBlastShock = shock;
			ZDynamicMusic.AddPanic( shock * 2.2f );
		}

		// Close-range sub-bass pressure chest-thump on UI mixer ONLY for genuine nearby blasts (<420 HU)
		// so mid/long-range explosions preserve crisp 3D spatial directionality.
		if ( !underwater && dist < 420f )
		{
			float thumpProx = Math.Clamp( 1f - dist / 420f, 0f, 1f );
			float thumpVol = Math.Clamp( thumpProx * thumpProx * 0.58f * intensity, 0.06f, 0.68f );
			// Respect MSA Sordin active ear-pro impulse compression on UI sub-bass transient (#450 #4)
			bool hasEarPro = ZPlayer.Local.IsValid()
				&& (ZPlayer.Local.Organism?.Alive ?? false)
				&& (string.Equals( ZPlayer.Local.Armor?.EarsId, "headphones1", StringComparison.OrdinalIgnoreCase )
					|| (ZPlayer.Local.Armor?.MutesTinnitus == true));
			if ( hasEarPro ) thumpVol *= 0.28f;
			float thumpPitch = Game.Random.Float( 0.56f, 0.66f );
			string subPath = (intensity >= 1.05f || radius >= 320f)
				? "mount://gmod/sound/snd_jack_bigsplodeclose.wav.vsnd"
				: "mount://gmod/sound/snd_jack_fragsplodeclose.wav.vsnd";
			ZMath.PlayMountedUi( subPath, thumpVol, thumpPitch, ZSounds.Explosion );
		}
	}

	/// <summary>Called by ZPlayerVoice while a remote walkie-talkie transmission is actively being received.</summary>
	public static void NotifyRadioVoiceActive( float holdSeconds = 0.25f )
	{
		if ( Application.IsDedicatedServer ) return;
		float target = Time.Now + Math.Clamp( holdSeconds, 0.05f, 1.0f );
		if ( _radioVoiceUntil > Time.Now + 5f ) _radioVoiceUntil = 0f;
		if ( target > _radioVoiceUntil ) _radioVoiceUntil = target;
	}

	private void EnsureProcessors()
	{
		if ( !_spatialConfigured )
		{
			_spatialConfigured = true;
			try
			{
				var master = Mixer.Master;
				if ( master is not null )
				{
					// Exclude dynamic non-occluding Z-City entities from SoundSimulationSystem occlusion/diffraction raycasts
					// so ragdolls, weapons, corpses, and pickups never falsely muffle or distort 3D audio direction.
					var ignored = master.IgnoredTags;
					if ( ignored is not null )
					{
						ignored.Add( "ragdoll" );
						ignored.Add( "ragdoll_pass" );
						ignored.Add( "ragdoll_fast" );
						ignored.Add( "playerbody" );
						ignored.Add( "weapon" );
						ignored.Add( "localweapon" );
						ignored.Add( "corpse" );
						ignored.Add( "pickup" );
						ignored.Add( "bullet" );
						ignored.Add( "effect" );
					}
					if ( master.MaxVoices < 128 ) master.MaxVoices = 128;
				}
				var gameMix = Mixer.FindMixerByName( "Game" );
				if ( gameMix is not null && gameMix.MaxVoices < 128 )
					gameMix.MaxVoices = 128;
			}
			catch { }
		}

		if ( _attachedMixer is null )
		{
			var mixer = Mixer.FindMixerByName( "Game" ) ?? Mixer.Master;
			if ( mixer is not null )
			{
				try
				{
					_lowPass = new LowPassProcessor { Frequency = 20000f, Resonance = 0.7f, Mix = 0f, Enabled = false };
					_highPass = new HighPassProcessor { Frequency = 20f, Resonance = 0.7f, Mix = 0f, Enabled = false };
					mixer.AddProcessor( _lowPass );
					mixer.AddProcessor( _highPass );
					_attachedMixer = mixer;
				}
				catch
				{
					_attachedMixer = null;
					_lowPass = null;
					_highPass = null;
				}
			}
		}

		if ( _voiceMixer is null )
		{
			var vMixer = Mixer.FindMixerByName( "Voice" );
			if ( vMixer is not null && vMixer != _attachedMixer )
			{
				try
				{
					_voiceLowPass = new LowPassProcessor { Frequency = 20000f, Resonance = 0.7f, Mix = 0f, Enabled = false };
					_voiceHighPass = new HighPassProcessor { Frequency = 20f, Resonance = 0.7f, Mix = 0f, Enabled = false };
					vMixer.AddProcessor( _voiceLowPass );
					vMixer.AddProcessor( _voiceHighPass );
					_voiceMixer = vMixer;
				}
				catch
				{
					_voiceMixer = null;
					_voiceLowPass = null;
					_voiceHighPass = null;
				}
			}
		}
	}

	private bool CheckUnderwater( ZPlayer ply, float now )
	{
		if ( ply.IsValid() && ply.Fake?.IsFaked != true && ply.GetComponent<MoveModeSwim>() is { WaterLevel: >= 0.85f } )
			return true;

		if ( now >= _nextWaterProbe || _nextWaterProbe > now + 2f )
		{
			_nextWaterProbe = now + 0.08f;
			_cachedCamUnderwater = false;
			if ( Scene.IsValid() )
			{
				Vector3 probePos;
				bool hasProbe = false;
				if ( Scene.Camera.IsValid() )
				{
					probePos = Scene.Camera.WorldPosition;
					hasProbe = true;
				}
				else if ( ply.IsValid() )
				{
					probePos = ply.GetEyeTransform().Position;
					hasProbe = true;
				}
				else
				{
					probePos = Vector3.Zero;
				}

				if ( hasProbe )
				{
					var tr = Scene.Trace.Sphere( 2f, probePos, probePos )
						.WithTag( "water" )
						.HitTriggersOnly()
						.Run();
					_cachedCamUnderwater = tr.Hit;
				}
			}
		}
		return _cachedCamUnderwater;
	}

	private void Tick()
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		if ( Scene.IsEditor )
		{
			StopLoopsImmediate();
			ResetMixersSilent();
			return;
		}

		var ply = ZPlayer.Local;
		var org = ply.IsValid() && ply.Organism.IsValid() ? ply.Organism : null;
		var gm = ZGameManager.Current;
		bool roundActive = !gm.IsValid() || gm.State == ZRoundState.Active;
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		float now = Time.Now;

		EnsureProcessors();
		EnsurePreloadedSensory();
		ZGModContent.DecayTinnitusFactor( dt );

		// Determine active Source DSP equivalent (cl_main.lua:128-133, 399-435, cl_screeneffects.lua:124-168)
		bool alive = org is { Alive: true };
		if ( org is null )
		{
			_wasAlive = false;
			_deathFadeUntil = 0f;
		}
		else if ( alive )
		{
			_wasAlive = true;
			_deathFadeUntil = 0f;
		}
		else
		{
			if ( _wasAlive && roundActive )
				_deathFadeUntil = now + 3f; // ~3s death blackout before resetting to clean spectator audio
			_wasAlive = false;
			_tinnitusSoundFactor = 0f;
			_blastConcussion = 0f;
			_pendingBlastShock = 0f;
			ZGModContent.ResetTinnitusFactor(); // cleanly zero static shoot tinnitus accumulator across lives
		}
		if ( _deathFadeUntil > now + 5f ) _deathFadeUntil = 0f;

		if ( _pendingBlastShock > 0f )
		{
			if ( alive ) _blastConcussion = MathF.Max( _blastConcussion, _pendingBlastShock );
			_pendingBlastShock = 0f;
		}
		if ( _blastConcussion > 0.001f )
			_blastConcussion = MathF.Max( 0f, _blastConcussion - dt * (0.48f + _blastConcussion * 0.35f) );
		else
			_blastConcussion = 0f;

		bool otrub = alive && org.Otrub && roundActive;
		bool deathBlackout = !alive && roundActive && now < _deathFadeUntil;
		bool underwater = CheckUnderwater( ply, now );
		float tinRem = alive ? org.GetTinnitusRemaining() : 0f;
		bool deafened = alive && !otrub && (tinRem > 0.2f || _blastConcussion > 0.08f);
		bool heavyMuffle = alive && !otrub && (org.Disorientation > 3f || org.BrainNorm > 0.2f
			|| (ply.Weapons?.IsSuiciding ?? false)
			|| ply.PlayerClass == ZPlayerClassId.HeadcrabZombie);
		bool goPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool gasMask = alive && (ply.Armor?.HasGasMask == true
			|| string.Equals( ply.Armor?.FaceId, "gasmask1", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( ply.Armor?.FaceId, "mask1", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( ply.Armor?.FaceId, "mask2", StringComparison.OrdinalIgnoreCase ));
		bool hasSordin = alive && (string.Equals( ply.Armor?.EarsId, "headphones1", StringComparison.OrdinalIgnoreCase )
			|| (ply.Armor?.MutesTinnitus == true));

		if ( _lowPass is not null && _highPass is not null )
		{
			if ( otrub || deathBlackout )
			{
				// DSP 17: unconscious / 3s death blackout heavy low-pass (resets for spectators after blackout)
				_lowPass.Enabled = true;
				_lowPass.Frequency = 420f;
				_lowPass.Resonance = 0.7f;
				_lowPass.Mix = 1.0f;
				_highPass.Enabled = false;
				_highPass.Mix = 0f;
			}
			else if ( underwater )
			{
				// DSP 17: underwater heavy low-pass
				_lowPass.Enabled = true;
				_lowPass.Frequency = 520f;
				_lowPass.Resonance = 0.85f;
				_lowPass.Mix = 0.96f;
				_highPass.Enabled = false;
				_highPass.Mix = 0f;
			}
			else if ( heavyMuffle || deafened )
			{
				// DSP 130 / 32: disoriented / brain trauma / concussion-tinnitus deafening
				float lpFreq = 20000f;
				float lpMix = 0f;
				if ( heavyMuffle )
				{
					lpFreq = 950f;
					lpMix = 0.85f;
				}
				if ( deafened )
				{
					float tinFrac = Math.Clamp( tinRem / 8f, 0f, 1f );
					float concFrac = Math.Clamp( _blastConcussion, 0f, 1f );
					float combined = MathF.Max( tinFrac, concFrac );
					float tinFreq = MathX.Lerp( 2600f, concFrac > tinFrac ? 520f : 820f, combined );
					float tinMix = Math.Clamp( 0.35f + combined * 0.55f, 0.35f, 0.90f );
					lpFreq = MathF.Min( lpFreq, tinFreq );
					lpMix = MathF.Max( lpMix, tinMix );
				}
				_lowPass.Enabled = true;
				_lowPass.Frequency = lpFreq;
				_lowPass.Resonance = 0.75f;
				_lowPass.Mix = lpMix;
				_highPass.Enabled = false;
				_highPass.Mix = 0f;
			}
			else if ( goPro )
			{
				// DSP 55: tinny bodycam small-speaker
				_highPass.Enabled = true;
				_highPass.Frequency = 380f;
				_highPass.Resonance = 0.7f;
				_highPass.Mix = 0.65f;
				_lowPass.Enabled = true;
				_lowPass.Frequency = 5200f;
				_lowPass.Resonance = 0.7f;
				_lowPass.Mix = 0.55f;
			}
			else if ( gasMask )
			{
				// DSP 16: subtle gas mask / welding mask muffling
				_lowPass.Enabled = true;
				_lowPass.Frequency = 3600f;
				_lowPass.Resonance = 0.7f;
				_lowPass.Mix = 0.35f;
				_highPass.Enabled = false;
				_highPass.Mix = 0f;
			}
			else if ( hasSordin )
			{
				// MSA Sordin Supreme active headset EQ (crisp ambient voice/footstep band; impulse compression is applied per-sound)
				_highPass.Enabled = true;
				_highPass.Frequency = 150f;
				_highPass.Resonance = 0.7f;
				_highPass.Mix = 0.30f;
				_lowPass.Enabled = false;
				_lowPass.Mix = 0f;
			}
			else
			{
				// 100% transparent baseline when healthy
				_lowPass.Enabled = false;
				_lowPass.Mix = 0f;
				_highPass.Enabled = false;
				_highPass.Mix = 0f;
			}
		}

		// Voice mixer DSP: muffle voice chat when unconscious/death-blackout/underwater, or apply VHF radio bandpass on walkie-talkie reception
		if ( _voiceLowPass is not null && _voiceHighPass is not null )
		{
			if ( _radioVoiceUntil > now + 5f ) _radioVoiceUntil = 0f;
			bool radioRx = now < _radioVoiceUntil;
			if ( otrub || deathBlackout || underwater )
			{
				_voiceLowPass.Enabled = true;
				_voiceLowPass.Frequency = 480f;
				_voiceLowPass.Resonance = 0.75f;
				_voiceLowPass.Mix = 0.92f;
				_voiceHighPass.Enabled = false;
				_voiceHighPass.Mix = 0f;
			}
			else if ( radioRx )
			{
				// Walkie-talkie VHF narrow bandpass (420 Hz .. 3100 Hz)
				_voiceHighPass.Enabled = true;
				_voiceHighPass.Frequency = 420f;
				_voiceHighPass.Resonance = 0.85f;
				_voiceHighPass.Mix = 0.85f;
				_voiceLowPass.Enabled = true;
				_voiceLowPass.Frequency = 3100f;
				_voiceLowPass.Resonance = 0.85f;
				_voiceLowPass.Mix = 0.85f;
			}
			else
			{
				_voiceLowPass.Enabled = false;
				_voiceLowPass.Mix = 0f;
				_voiceHighPass.Enabled = false;
				_voiceHighPass.Mix = 0f;
			}
		}

		// Tinnitus & otrub soundfade ducking (cl_main.lua:84-104, 399-428)
		// Source `soundfade 100` = silent; tinnitus lerps factor toward min(tinRem*7.5, 120) at dt*2.5
		if ( _attachedMixer is not null )
		{
			float desiredTinFactor = (alive && tinRem > 0.05f) ? MathF.Min( tinRem * 7.5f, 120f ) : 0f;
			_tinnitusSoundFactor = MathX.Lerp( _tinnitusSoundFactor, desiredTinFactor, Math.Clamp( dt * 2.5f, 0f, 1f ) );

			float targetVol = 1.0f;
			if ( otrub || deathBlackout ) targetVol = 0.02f;
			else if ( underwater ) targetVol = 0.78f;
			else
			{
				if ( _tinnitusSoundFactor > 0.5f )
				{
					float factor = Math.Clamp( _tinnitusSoundFactor, 0f, 100f ) / 100f;
					targetVol = MathF.Min( targetVol, Math.Clamp( 1f - factor, 0.05f, 1f ) );
				}
				if ( _blastConcussion > 0.06f )
				{
					targetVol = MathF.Min( targetVol, Math.Clamp( 1f - _blastConcussion * 0.58f, 0.34f, 1f ) );
				}
			}
			float fadeRate = _blastConcussion > 0.25f && targetVol < _soundFade ? dt * 14f : dt * 2.5f;
			_soundFade = MathX.Lerp( _soundFade, targetVol, Math.Clamp( fadeRate, 0f, 1f ) );
			_attachedMixer.Volume = _soundFade;
		}

		// Run wind (>250 HU/s) & fall static (-vel.z > 700 HU/s) (cl_utility.lua:778-902)
		TickWindLoops( ply, alive, otrub, underwater, dt, now );

		// Organism sensory loops: pain beat, 5-stage brain hemorrhage, assimilation, and gasmask breathing (cl_screeneffects.lua, sh_equiprender.lua)
		TickSensoryLoops( ply, org, alive, otrub, underwater, dt );
	}

	private void EnsurePreloadedSensory()
	{
		if ( _preloadedSensory || !ZGModContent.IsGModMounted ) return;
		_preloadedSensory = true;
		ZGModContent.PreloadSound( "mount://gmod/sound/zbattle/pain_beat.ogg.vsnd" );
		for ( int i = 1; i <= 5; i++ )
			ZGModContent.PreloadSound( $"mount://gmod/sound/zcitysnd/real_sonar/brainhemorrhagestage{i}.mp3.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/zbattle/furry/conversion/assimilation_noise3.ogg.vsnd" );
		ZGModContent.PreloadSound( ZGModAssets.SndBreathNormal );
		ZGModContent.PreloadSound( "mount://gmod/sound/snds_jack_hmcd_breathing/m1.wav.vsnd" );
		for ( int i = 1; i <= 8; i++ )
			ZGModContent.PreloadSound( $"mount://gmod/sound/radio/voip_end_transmit_beep_0{i}.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/radiotune.mp3.vsnd" );
		for ( int i = 1; i <= 10; i++ )
			ZGModContent.PreloadSound( $"mount://gmod/sound/radiorandom/radio{i}.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://hl2/sound/common/talk.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/common/talk.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_peep.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/buttons/blip1.wav.vsnd" );
		for ( int i = 2; i <= 5; i++ )
			ZGModContent.PreloadSound( $"mount://gmod/sound/player/weapon_draw_0{i}.wav.vsnd" );

		// Immediate explosion & visceral melee core preloads so first grenade/melee never hits cold cache (BUG 4 & BUG 6)
		for ( int i = 1; i <= 3; i++ )
		{
			ZGModContent.PreloadSound( $"mount://gmod/sound/m67/m67_detonate_0{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/m67/m67_detonate_far_dist_0{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/ied/ied_detonate_0{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/ied/ied_detonate_dist_0{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/weapons/tfa/melee_hit_world{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/physics/concrete/concrete_impact_hard{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/physics/metal/metal_canister_impact_hard{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/npc/zombie/claw_strike{i}.wav.vsnd" );
		}
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_bigsplodeclose.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_fragsplodeclose.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/mortar_strike_far_dist_03.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_explosion_debris.mp3.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_debris.mp3.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/m67/water/m67_water_detonate_01.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/iedins/water/ied_water_detonate_01.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/grenades/grenade_flash_start_indoor_distant.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/grenades/grenade_flash_start_outdoor_distant.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_fireworkpop5.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_fireworksplodeclose.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_fireworksplodefar.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/weapons/molotov/molotov_detonate.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_firebomb.wav.vsnd" );
		foreach ( string w in new[] { "01", "02", "03", "04", "05", "06", "07", "09", "010" } )
			ZGModContent.PreloadSound( $"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave{w}.wav.vsnd" );

		for ( int i = 1; i <= 6; i++ )
		{
			ZGModContent.PreloadSound( $"mount://gmod/sound/weapons/melee/blunt_heavy{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/weapons/tfa/melee{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/physics/flesh/flesh_impact_hard{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/physics/body/body_medium_impact_hard{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/physics/body/body_medium_impact_soft{i}.wav.vsnd" );
		}
		for ( int i = 1; i <= 4; i++ )
		{
			ZGModContent.PreloadSound( $"mount://gmod/sound/pwb/weapons/knife/hit{i}.wav.vsnd" );
			ZGModContent.PreloadSound( $"mount://gmod/sound/physics/wood/wood_crate_impact_hard{i}.wav.vsnd" );
		}
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_knifestab.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_knifehit.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_slash.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_axehit.wav.vsnd" );
		for ( int i = 2; i <= 4; i++ )
			ZGModContent.PreloadSound( $"mount://hl2/sound/physics/body/body_medium_break{i}.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/weapons/slam/throw.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/tasty/empty.wav.vsnd" );
	}

	private void TickSensoryLoops( ZPlayer ply, ZOrganism org, bool alive, bool otrub, bool underwater, float dt )
	{
		if ( !alive || !ply.IsValid() || !org.IsValid() || !ZGModContent.IsGModMounted )
		{
			StopSensoryLoops( 0.15f );
			return;
		}

		var uiMixer = Mixer.FindMixerByName( "UI" );

		// 1. Pain heartbeat throb (cl_screeneffects.lua:376-386, 412-418, 517-519; capped <= 0.95f to avoid UI mixer clipping, #434 #8)
		float painRaw = MathF.Max( org.Pain - 15f, 0f ) * (otrub ? 0.2f : 1f);
		_painLerp = ZMath.LerpFT( 0.05f, _painLerp, painRaw, dt );
		float painVol = Math.Clamp( ZMath.Remap( _painLerp, 0f, 120f, 0f, 1.2f ), 0f, 0.95f );
		UpdateLoopSound( ref _painBeatHandle, "mount://gmod/sound/zbattle/pain_beat.ogg.vsnd", painVol, painVol, 1f, uiMixer );

		// 2. Brain hemorrhage 5-stage sonar loop (cl_screeneffects.lua:315-321, 533-566)
		float brainNorm = org.BrainNorm;
		if ( brainNorm > 0.01f )
		{
			int stage = 1;
			for ( int i = 0; i < BrainHemThresholds.Length; i++ )
			{
				if ( BrainHemThresholds[i] < brainNorm )
					stage = i + 1;
			}
			if ( stage != _brainHemStage )
			{
				try { if ( _brainHemHandle.IsValid() ) _brainHemHandle.Stop( 0.15f ); } catch { }
				_brainHemHandle = null;
				_brainHemStage = stage;
			}
			float hemVol = Math.Clamp( !otrub ? brainNorm * 2f : 0f, 0f, 1f );
			UpdateLoopSound( ref _brainHemHandle, $"mount://gmod/sound/zcitysnd/real_sonar/brainhemorrhagestage{stage}.mp3.vsnd", hemVol, hemVol, 1f, uiMixer );
		}
		else if ( _brainHemHandle.IsValid() || _brainHemStage != 0 )
		{
			try { if ( _brainHemHandle.IsValid() ) _brainHemHandle.Stop( 0.2f ); } catch { }
			_brainHemHandle = null;
			_brainHemStage = 0;
		}

		// 3. Pathowogen assimilation loop (cl_screeneffects.lua:419-453)
		_assimLerp = ZMath.LerpFT( 0.01f, _assimLerp, MathF.Max( org.Assimilated, 0f ), dt );
		if ( _assimLerp > 0.001f )
		{
			float assimVol = Math.Clamp( _assimLerp * 2f, 0f, 1f );
			UpdateLoopSound( ref _assimHandle, "mount://gmod/sound/zbattle/furry/conversion/assimilation_noise3.ogg.vsnd", assimVol, assimVol, 1f, uiMixer );
		}
		else if ( _assimHandle.IsValid() )
		{
			try { _assimHandle.Stop( 0.2f ); } catch { }
			_assimHandle = null;
		}

		// 4. GasMask breathing loop ONLY when wearing gasmask and pulse <= 85 (sh_equiprender.lua:331-345, 384-389)
		// Includes clean 16-bit PCM fallback if MS-ADPCM (fmtTag=2) breath_normal.wav fails to decode in s&box (#433 #2)
		bool hasRealGasMask = ply.Armor?.HasGasMask == true
			|| string.Equals( ply.Armor?.FaceId, "gasmask1", StringComparison.OrdinalIgnoreCase );
		bool wantGasBreath = !otrub && !underwater && hasRealGasMask && org.Pulse <= 85f;
		if ( wantGasBreath )
		{
			if ( _gasMaskBreathWaitSince <= 0f || _gasMaskBreathWaitSince > Time.Now + 2f )
				_gasMaskBreathWaitSince = Time.Now;
			UpdateLoopSound( ref _gasMaskBreathHandle, ZGModAssets.SndBreathNormal, 0.22f, 0.22f, 1f, uiMixer );
			if ( !_gasMaskBreathHandle.IsValid() && Time.Now - _gasMaskBreathWaitSince > 0.75f )
				UpdateLoopSound( ref _gasMaskBreathHandle, "mount://gmod/sound/snds_jack_hmcd_breathing/m1.wav.vsnd", 0.16f, 0.16f, 0.86f, uiMixer );
		}
		else if ( _gasMaskBreathHandle.IsValid() || _gasMaskBreathWaitSince > 0f )
		{
			try { if ( _gasMaskBreathHandle.IsValid() ) _gasMaskBreathHandle.Stop( 0.08f ); } catch { }
			_gasMaskBreathHandle = null;
			_gasMaskBreathWaitSince = 0f;
		}
	}

	private void TickWindLoops( ZPlayer ply, bool alive, bool otrub, bool underwater, float dt, float now )
	{
		if ( !alive || otrub || underwater || !ply.IsValid() )
		{
			StopWindLoops( 0.15f );
			return;
		}

		Vector3 vel;
		bool airborne;
		if ( ply.Fake?.IsFaked == true )
		{
			vel = ply.Fake.GetPelvisVelocity();
			airborne = true;
		}
		else
		{
			vel = ply.GetVelocity();
			airborne = !(ply.Controller?.IsOnGround ?? true);
		}

		float spd = vel.Length;
		float targetRun = spd > 250f ? Math.Clamp( spd / 1400f, 0f, 1f ) : 0f;
		_runWindVol = ZMath.LerpFT( 0.05f, _runWindVol, targetRun, dt );
		UpdateLoopSound( ref _runWindHandle, "mount://gmod/sound/zcity/other/runwind.wav.vsnd", _runWindVol, targetRun, Math.Clamp( spd / 700f, 1f, 3f ) );

		float fallSpd = airborne ? -vel.z : 0f;
		float targetFall = fallSpd > 700f ? 1.0f : 0f;
		_fallStaticVol = ZMath.LerpFT( 0.05f, _fallStaticVol, targetFall, dt );
		UpdateLoopSound( ref _fallStaticHandle, "mount://gmod/sound/zcity/other/fallstatic.wav.vsnd", _fallStaticVol, targetFall, 1f );

		if ( fallSpd > 700f && now >= _nextFallShake )
		{
			_nextFallShake = now + 0.08f;
			ply.AddSuppression( 0.05f );
			float mag = Math.Clamp( (fallSpd - 500f) / 500f, 0.2f, 2.5f );
			ply.AddCameraPunch( ZMath.AngleRand( -mag, mag ) * 0.18f );
		}
	}

	private static void UpdateLoopSound( ref SoundHandle handle, string canonical, float vol, float targetVol, float pitch, Mixer targetMixer = null )
	{
		if ( vol <= 0.015f )
		{
			if ( handle.IsValid() ) { try { handle.Stop( 0.2f ); } catch { } handle = null; }
			return;
		}
		if ( !handle.IsValid() || handle.Finished )
		{
			// Never start a fresh handle while fading out
			if ( targetVol <= 0.015f )
			{
				handle = null;
				return;
			}
			var sf = ZGModContent.TryGetSoundFile( canonical );
			if ( sf is null ) return;
			handle = Sound.PlayFile( sf );
			if ( handle.IsValid() )
			{
				if ( targetMixer is not null ) handle.TargetMixer = targetMixer;
				handle.ListenLocal = true;
			}
		}
		if ( handle.IsValid() )
		{
			handle.Volume = vol;
			handle.Pitch = Math.Clamp( pitch, 0.25f, 3.5f );
		}
	}

	private void StopWindLoops( float fade = 0f )
	{
		try { if ( _runWindHandle.IsValid() ) _runWindHandle.Stop( fade ); } catch { }
		try { if ( _fallStaticHandle.IsValid() ) _fallStaticHandle.Stop( fade ); } catch { }
		_runWindHandle = null;
		_fallStaticHandle = null;
		_runWindVol = 0f;
		_fallStaticVol = 0f;
	}

	private void StopSensoryLoops( float fade = 0f )
	{
		try { if ( _painBeatHandle.IsValid() ) _painBeatHandle.Stop( fade ); } catch { }
		try { if ( _brainHemHandle.IsValid() ) _brainHemHandle.Stop( fade ); } catch { }
		try { if ( _assimHandle.IsValid() ) _assimHandle.Stop( fade ); } catch { }
		try { if ( _gasMaskBreathHandle.IsValid() ) _gasMaskBreathHandle.Stop( fade ); } catch { }
		_painBeatHandle = null;
		_brainHemHandle = null;
		_assimHandle = null;
		_gasMaskBreathHandle = null;
		_gasMaskBreathWaitSince = 0f;
		_brainHemStage = 0;
		_painLerp = 0f;
		_assimLerp = 0f;
	}

	private void StopLoopsImmediate( float fade = 0f )
	{
		StopWindLoops( fade );
		StopSensoryLoops( fade );
	}

	private void ResetMixersSilent()
	{
		if ( _lowPass is not null ) { _lowPass.Enabled = false; _lowPass.Mix = 0f; }
		if ( _highPass is not null ) { _highPass.Enabled = false; _highPass.Mix = 0f; }
		if ( _voiceLowPass is not null ) { _voiceLowPass.Enabled = false; _voiceLowPass.Mix = 0f; }
		if ( _voiceHighPass is not null ) { _voiceHighPass.Enabled = false; _voiceHighPass.Mix = 0f; }
		if ( _attachedMixer is not null ) { try { _attachedMixer.Volume = 1.0f; } catch { } }
		_soundFade = 1f;
		_tinnitusSoundFactor = 0f;
		_blastConcussion = 0f;
		_pendingBlastShock = 0f;
		_deathFadeUntil = 0f;
	}

	public override void Dispose()
	{
		StopLoopsImmediate( 0f );
		_radioVoiceUntil = 0f;
		_tinnitusSoundFactor = 0f;
		_blastConcussion = 0f;
		_pendingBlastShock = 0f;
		_lastBlastPunchTime = -10f;
		_lastBlastPunchPos = Vector3.Zero;
		_deathFadeUntil = 0f;
		_wasAlive = false;
		ZGModContent.ResetTinnitusFactor();
		if ( _attachedMixer is not null )
		{
			try { if ( _lowPass is not null ) _attachedMixer.RemoveProcessor( _lowPass ); } catch { }
			try { if ( _highPass is not null ) _attachedMixer.RemoveProcessor( _highPass ); } catch { }
			try { _attachedMixer.Volume = 1.0f; } catch { }
		}
		if ( _voiceMixer is not null )
		{
			try { if ( _voiceLowPass is not null ) _voiceMixer.RemoveProcessor( _voiceLowPass ); } catch { }
			try { if ( _voiceHighPass is not null ) _voiceMixer.RemoveProcessor( _voiceHighPass ); } catch { }
		}
		_attachedMixer = null;
		_lowPass = null;
		_highPass = null;
		_voiceMixer = null;
		_voiceLowPass = null;
		_voiceHighPass = null;
		base.Dispose();
	}
}

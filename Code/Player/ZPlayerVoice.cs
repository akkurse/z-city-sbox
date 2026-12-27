using Sandbox.Audio;
using Sandbox.Movement;

namespace ZCity;

public sealed class ZVoiceMuteEntry
{
	public bool Muted { get; set; }
	public float Volume { get; set; } = 1f;
}

public sealed class ZVoiceMuteSaveData
{
	public bool MuteAll { get; set; }
	public bool MuteSpectators { get; set; }
	public Dictionary<string, ZVoiceMuteEntry> Entries { get; set; } = new();
}

/// <summary>
/// Client-persisted voice mute & per-player volume manager (cl_init.lua:369-591, zcity/muted.json).
/// Shared between ZPlayerVoice and ZScoreboard (bind reactivity via Version).
/// </summary>
public static class ZVoiceMute
{
	private const string SaveFile = "zcity/muted.json";

	private static bool _loaded;
	private static ZVoiceMuteSaveData _data = new();

	public static int Version { get; private set; }

	public static bool MuteAll
	{
		get { EnsureLoaded(); return _data.MuteAll; }
		set
		{
			EnsureLoaded();
			if ( _data.MuteAll == value ) return;
			_data.MuteAll = value;
			Version++;
			Save();
		}
	}

	public static bool MuteSpectators
	{
		get { EnsureLoaded(); return _data.MuteSpectators; }
		set
		{
			EnsureLoaded();
			if ( _data.MuteSpectators == value ) return;
			_data.MuteSpectators = value;
			Version++;
			Save();
		}
	}

	private static void EnsureLoaded()
	{
		if ( _loaded ) return;
		_loaded = true;
		try
		{
			if ( FileSystem.Data.FileExists( SaveFile ) )
			{
				var loaded = FileSystem.Data.ReadJson<ZVoiceMuteSaveData>( SaveFile );
				if ( loaded is not null )
				{
					loaded.Entries ??= new();
					_data = loaded;
				}
			}
		}
		catch { }
	}

	private static void Save()
	{
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteJson( SaveFile, _data );
		}
		catch { }
	}

	public static string GetOwnerKey( Component c )
	{
		var owner = c.IsValid() ? c.Network?.Owner : null;
		if ( owner is null ) return "";
		return owner.SteamId != 0 ? owner.SteamId.ToString() : owner.Id.ToString();
	}

	public static string GetOwnerKey( ulong steamId ) => steamId != 0 ? steamId.ToString() : "";
	public static string GetOwnerKey( Guid connId ) => connId != Guid.Empty ? connId.ToString() : "";

	public static bool IsMuted( Component c ) => IsMuted( GetOwnerKey( c ) );
	public static bool IsMuted( ulong steamId ) => IsMuted( GetOwnerKey( steamId ) );
	public static bool IsMuted( Guid connId ) => IsMuted( GetOwnerKey( connId ) );

	public static bool IsMuted( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return false;
		EnsureLoaded();
		return _data.Entries.TryGetValue( key, out var e ) && e is { Muted: true };
	}

	public static void SetMuted( Component c, bool muted ) => SetMuted( GetOwnerKey( c ), muted );
	public static void SetMuted( ulong steamId, bool muted ) => SetMuted( GetOwnerKey( steamId ), muted );
	public static void SetMuted( Guid connId, bool muted ) => SetMuted( GetOwnerKey( connId ), muted );

	public static void SetMuted( string key, bool muted )
	{
		if ( string.IsNullOrEmpty( key ) ) return;
		EnsureLoaded();
		if ( !_data.Entries.TryGetValue( key, out var e ) || e is null )
		{
			e = new ZVoiceMuteEntry();
			_data.Entries[key] = e;
		}
		if ( e.Muted == muted ) return;
		e.Muted = muted;
		Version++;
		Save();
	}

	public static bool ToggleMute( Component c ) => ToggleMute( GetOwnerKey( c ) );
	public static bool ToggleMute( ulong steamId ) => ToggleMute( GetOwnerKey( steamId ) );
	public static bool ToggleMute( Guid connId ) => ToggleMute( GetOwnerKey( connId ) );

	public static bool ToggleMute( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return false;
		bool next = !IsMuted( key );
		SetMuted( key, next );
		return next;
	}

	public static float GetVolume( Component c ) => GetVolume( GetOwnerKey( c ) );
	public static float GetVolume( ulong steamId ) => GetVolume( GetOwnerKey( steamId ) );
	public static float GetVolume( Guid connId ) => GetVolume( GetOwnerKey( connId ) );

	public static float GetVolume( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return 1f;
		EnsureLoaded();
		if ( _data.Entries.TryGetValue( key, out var e ) && e is not null )
			return float.IsFinite( e.Volume ) ? Math.Clamp( e.Volume, 0f, 1f ) : 1f;
		return 1f;
	}

	public static void SetVolume( Component c, float volume ) => SetVolume( GetOwnerKey( c ), volume );
	public static void SetVolume( ulong steamId, float volume ) => SetVolume( GetOwnerKey( steamId ), volume );
	public static void SetVolume( Guid connId, float volume ) => SetVolume( GetOwnerKey( connId ), volume );

	public static void SetVolume( string key, float volume )
	{
		if ( string.IsNullOrEmpty( key ) ) return;
		if ( !float.IsFinite( volume ) ) volume = 1f;
		volume = Math.Clamp( volume, 0f, 1f );
		EnsureLoaded();
		if ( !_data.Entries.TryGetValue( key, out var e ) || e is null )
		{
			e = new ZVoiceMuteEntry();
			_data.Entries[key] = e;
		}
		if ( MathF.Abs( e.Volume - volume ) < 0.001f ) return;
		e.Volume = volume;
		Version++;
		Save();
	}
}

public enum ZLocalVoiceMode
{
	None,
	Proximity,
	Whisper,
	Radio,
	Combine,
	Dead
}

/// <summary>
/// Single unified networked Voice component attached to ZPlayerData BEFORE NetworkSpawn so VoiceId matches
/// across all clients and s&amp;box VoiceChatSystem.LocalVoice ALWAYS binds cleanly to this one component.
/// Seamlessly serves 3D proximity / whisper / radio / Combine voice while alive (driven by ZPlayerVoice)
/// and 2D dead-to-dead spectator voice while dead/spectating.
/// </summary>
public sealed class ZProximityVoice : Voice
{
	public bool AllowHear { get; set; } = true;
	public bool AllowTransmit { get; set; } = true;
	public bool IsRadioOrGlobal { get; set; }
	public bool IsDeadSpectator { get; set; }
	public float MaxHearDistance { get; set; } = ZPlayerVoice.NormalProximityDistance;
	internal float LastLivingDriveAt { get; set; } = -10f;

	private ZPlayerData _cachedPd;

	protected override void OnStart()
	{
		_cachedPd = GetComponent<ZPlayerData>();
		PushToTalkInput = "Voice";
		Mode = ActivateMode.PushToTalk;
		Distance = ZPlayerVoice.NormalProximityDistance;
		Falloff = ZPlayerVoice.ProximityFalloff;
	}

	protected override void OnDestroy()
	{
		if ( Connection.Local is not null && GameObject.Network.Owner == Connection.Local )
			ZPlayerVoice.LocalVoiceMode = ZLocalVoiceMode.None;
	}

	protected override void OnFixedUpdate()
	{
		var pd = _cachedPd.IsValid() ? _cachedPd : (_cachedPd = GetComponent<ZPlayerData>());
		if ( !pd.IsValid() || pd.IsBot || !Scene.IsValid() ) return;

		var activePly = pd.ActivePlayer;
		bool speakerAlive = pd.IsAlive && activePly.IsValid() && activePly.Organism is { IsValid: true, Alive: true };
		// While alive, ZPlayerVoice.OnUpdate drives proximity/radio/whisper/lip-sync every frame.
		if ( speakerAlive || Time.Now - LastLivingDriveAt < 0.15f )
			return;

		// Dead / spectating fallback: 2D dead-to-dead voice (also heard by everyone on RoundEnd/MapVote)
		IsDeadSpectator = true;
		IsRadioOrGlobal = false;
		WorldspacePlayback = false;
		LipSync = false;
		Renderer = null;

		bool isLocal = Connection.Local is not null && GameObject.Network.Owner == Connection.Local;
		bool localTyping = isLocal && (ZPlayer.ChatInputOpen
			|| Sandbox.UI.InputFocus.Current is Sandbox.UI.TextEntry
			|| Sandbox.UI.InputFocus.Next is Sandbox.UI.TextEntry);

		AllowTransmit = !localTyping;

		if ( isLocal )
		{
			if ( !localTyping )
			{
				Mode = ActivateMode.PushToTalk;
				PushToTalkInput = "Voice";
			}
			else
			{
				Mode = ActivateMode.Manual;
				IsListening = false;
			}

			if ( !localTyping && (IsRecording || IsListening) )
				ZPlayerVoice.LocalVoiceMode = ZLocalVoiceMode.Dead;
			else if ( ZPlayerVoice.LocalVoiceMode == ZLocalVoiceMode.Dead )
				ZPlayerVoice.LocalVoiceMode = ZLocalVoiceMode.None;
		}

		var localPly = ZPlayer.Local;
		bool localAlive = localPly.IsValid() && localPly.Organism.IsValid() && localPly.Organism.Alive;
		bool roundEnded = ZGameManager.Current?.State is ZRoundState.RoundEnd or ZRoundState.MapVote;
		float vol = (!localAlive || roundEnded) ? 1f : 0f;

		if ( !isLocal && vol > 0f && !Application.IsDedicatedServer )
		{
			string ownerKey = pd.GameObject.Network.Owner?.SteamId.ToString() ?? "";
			if ( ZVoiceMute.MuteAll || ZVoiceMute.MuteSpectators || (!string.IsNullOrEmpty( ownerKey ) && ZVoiceMute.IsMuted( ownerKey )) )
				vol = 0f;
			else if ( !string.IsNullOrEmpty( ownerKey ) )
				vol *= ZVoiceMute.GetVolume( ownerKey );
		}

		AllowHear = vol > 0.001f;
		Volume = vol;
	}

	protected override bool ShouldHearVoice( Connection connection )
	{
		if ( !base.ShouldHearVoice( connection ) ) return false;
		if ( IsDeadSpectator )
		{
			var localPly = ZPlayer.Local;
			bool localAlive = localPly.IsValid() && localPly.Organism.IsValid() && localPly.Organism.Alive;
			bool roundEnded = ZGameManager.Current?.State is ZRoundState.RoundEnd or ZRoundState.MapVote;
			return (!localAlive || roundEnded) && AllowHear && Volume > 0.001f;
		}
		return AllowHear && Volume > 0.001f;
	}

	protected override IEnumerable<Connection> ExcludeFilter()
	{
		var local = Connection.Local;
		if ( !AllowTransmit )
		{
			foreach ( var c in Connection.All )
			{
				if ( c != local ) yield return c;
			}
			yield break;
		}

		if ( IsDeadSpectator )
		{
			bool roundEnded = ZGameManager.Current?.State is ZRoundState.RoundEnd or ZRoundState.MapVote;
			if ( roundEnded ) yield break;
			foreach ( var c in Connection.All )
			{
				if ( c == local ) continue;
				var otherPd = ZPlayerData.For( c );
				if ( otherPd.IsValid() && otherPd.IsAlive && otherPd.ActivePlayer.IsValid() && otherPd.ActivePlayer.Organism is { Alive: true } )
					yield return c;
			}
			yield break;
		}

		if ( IsRadioOrGlobal ) yield break;

		var myPos = WorldPosition;
		float cutoff = MaxHearDistance + 260f;
		float cutoffSq = cutoff * cutoff;
		foreach ( var c in Connection.All )
		{
			if ( c == local ) continue;
			var pd = ZPlayerData.For( c );
			if ( !pd.IsValid() || !pd.IsAlive || !pd.ActivePlayer.IsValid() ) continue;
			var otherPly = pd.ActivePlayer;
			if ( otherPly.Organism is { Alive: true, Otrub: true } )
			{
				yield return c;
				continue;
			}
			if ( otherPly.GetEyeTransform().Position.DistanceSquared( myPos ) > cutoffSq )
				yield return c;
		}
	}
}

/// <summary>
/// 3D proximity voice chat with dead-to-dead spectator support, class voice rules
/// (Gordon/HeadcrabZombie mute, Combine global team radio), wall occlusion, underwater & mask muffling,
/// walkie-talkie VHF relay (power/tune/TX-RX beeps, VHF Voice-mixer bandpass & static), and 97.5 MHz FM station
/// (sv_comunication.lua, cl_utility.lua:691-697, weapon_walkie_talkie.lua).
/// </summary>
public sealed class ZPlayerVoice : Component
{
	public const float NormalProximityDistance = 1200f;
	public const float WhisperProximityDistance = 180f;

	public static readonly Curve ProximityFalloff = new(
		new Curve.Frame( 0.0f, 1.0f ),
		new Curve.Frame( 0.14f, 1.0f ),
		new Curve.Frame( 0.36f, 0.52f ),
		new Curve.Frame( 0.68f, 0.16f ),
		new Curve.Frame( 1.0f, 0.0f )
	);

	public static readonly Curve WhisperFalloff = new(
		new Curve.Frame( 0.0f, 0.88f ),
		new Curve.Frame( 0.25f, 0.62f ),
		new Curve.Frame( 0.65f, 0.18f ),
		new Curve.Frame( 1.0f, 0.0f )
	);

	public static ZLocalVoiceMode LocalVoiceMode { get; internal set; } = ZLocalVoiceMode.None;
	public static float LocalVoiceRadioMhz { get; private set; }

	private const float MaxRadioRange = 157000f; // ~4 km in Source HU (weapon_walkie_talkie.lua:7)
	private const int FmStationChannelTenths = 975; // 97.5 MHz receive-only FM station (weapon_walkie_talkie.lua:58-60)

	private ZProximityVoice _voice;
	private ZPlayer _cachedPly;
	private float _nextJawPain;
	private float _nextOcclTrace;
	private bool _wallOccluded;
	private float _nextWaterTrace;
	private bool _headSubmerged;
	private float _talkHoldUntil;
	private bool _wasRadioTx;
	private bool _radioStateInit;
	private bool _lastRadioEnabled;
	private int _lastRadioChannelTenths;
	private float _nextFmEventAt;
	private float _pendingFmPlayAt;
	private string _pendingFmClip;
	private SoundHandle _radioStaticHandle;
	private SoundHandle _fmHandle;

	protected override void OnStart()
	{
		_cachedPly = GetComponent<ZPlayer>();
		if ( _cachedPly is { IsBot: true } ) return;
		// Use the single persistent ZProximityVoice on ZPlayerData (guaranteed LocalVoice binding across spawns/deaths)
		_voice = _cachedPly?.PlayerData?.VoiceEmitter;
		if ( !_voice.IsValid() ) return;
		_voice.IsDeadSpectator = false;
		_voice.WorldspacePlayback = true;
		_voice.Distance = NormalProximityDistance;
		_voice.Falloff = ProximityFalloff;
		_voice.LipSync = true;
		_voice.Renderer = _cachedPly?.ActiveVisualRenderer ?? _cachedPly?.BodyRenderer;
		_voice.Mode = Voice.ActivateMode.PushToTalk;
		_voice.PushToTalkInput = "Voice";
	}

	protected override void OnDisabled()
	{
		if ( _cachedPly.IsValid() && _cachedPly.IsLocalHuman && LocalVoiceMode != ZLocalVoiceMode.Dead )
			LocalVoiceMode = ZLocalVoiceMode.None;
		CleanupAudio();
	}

	protected override void OnDestroy()
	{
		if ( _cachedPly.IsValid() && _cachedPly.IsLocalHuman && LocalVoiceMode != ZLocalVoiceMode.Dead )
			LocalVoiceMode = ZLocalVoiceMode.None;
		CleanupAudio();
	}

	private void CleanupAudio()
	{
		StopRadioStatic( 0f );
		StopFmStation( 0f );
		_wasRadioTx = false;
		_talkHoldUntil = 0f;
		_radioStateInit = false;
	}

	protected override void OnUpdate()
	{
		var ply = _cachedPly.IsValid() ? _cachedPly : (_cachedPly = GetComponent<ZPlayer>());
		var org = ply.IsValid() ? ply.Organism : null;
		if ( !ply.IsValid() || !org.IsValid() || ply.IsBot || !Scene.IsValid() )
		{
			CleanupAudio();
			return;
		}
		if ( !_voice.IsValid() )
			_voice = ply.PlayerData?.VoiceEmitter;
		if ( !_voice.IsValid() )
		{
			CleanupAudio();
			return;
		}

		// While dead, hand off cleanly to ZProximityVoice's 2D dead-to-dead spectator loop
		if ( !org.Alive )
		{
			CleanupAudio();
			return;
		}

		_voice.IsDeadSpectator = false;
		_voice.LastLivingDriveAt = Time.Now;

		// Anchor the 3D proximity voice emitter to the speaker's real head/mouth (tracks Fake ragdoll head too!)
		var speakerEyePos = ply.GetEyeTransform().Position;
		if ( _voice.GameObject != GameObject )
			_voice.GameObject.WorldPosition = speakerEyePos;

		// Keep lip-sync targeting the active visual renderer (GMod body / fake ragdoll / fallback citizen)
		_voice.LipSync = true;
		var vis = ply.ActiveVisualRenderer;
		if ( vis.IsValid() && _voice.Renderer != vis )
			_voice.Renderer = vis;

		float now = Time.Now;
		bool isLocal = ply.IsLocalHuman;
		bool localTyping = isLocal && (ZPlayer.ChatInputOpen
			|| Sandbox.UI.InputFocus.Current is Sandbox.UI.TextEntry
			|| Sandbox.UI.InputFocus.Next is Sandbox.UI.TextEntry);

		bool speakerAlive = org.Alive;
		bool submerged = speakerAlive && CheckSpeakerSubmerged( ply, now );

		var localData = ZPlayerData.Local;
		var localPly = ZPlayer.Local;
		bool localAlive = localPly.IsValid() && localPly.Organism.IsValid() && localPly.Organism.Alive;
		bool localOtrub = localAlive && localPly.Organism.Otrub;

		// Living speech rules (sv_comunication.lua:25, 144; sh_gordon.lua:538; sh_headcrabzombie.lua:393)
		// Dead players use ZSpectatorVoice on ZPlayerData; living players ALWAYS use 3D proximity (even in Waiting/Preparing/RoundEnd).
		bool classMuted = ply.PlayerClass is ZPlayerClassId.Gordon or ZPlayerClassId.HeadcrabZombie;
		bool livingCanSpeak = speakerAlive && !org.Otrub && !org.HoldingBreath
			&& org.O2 >= 15f && org.BrainNorm <= 0.05f && !classMuted;

		// Prevent typing 'v' in Chat / ZGameMenu or speaking while dead/unconscious from hot-micing Push-To-Talk
		if ( isLocal )
		{
			if ( livingCanSpeak && !localTyping )
			{
				_voice.Mode = Voice.ActivateMode.PushToTalk;
				_voice.PushToTalkInput = "Voice";
			}
			else
			{
				_voice.Mode = Voice.ActivateMode.Manual;
				_voice.IsListening = false;
			}
		}

		var speakerData = ply.PlayerData;
		bool speakerRadioOn = speakerData.IsValid() && speakerData.RadioEnabled;
		int speakerChannel = speakerData.IsValid() ? speakerData.RadioChannelTenths : -1;
		bool hasWalkie = ply.Inventory?.HasWeapon( "weapon_walkie_talkie" ) == true;
		bool isFmStation = speakerChannel == FmStationChannelTenths;

		// Watch synced walkie-talkie power toggle & frequency tuning on every client (weapon_walkie_talkie.lua:377, 415)
		if ( !Application.IsDedicatedServer && speakerData.IsValid() )
		{
			if ( !_radioStateInit )
			{
				_radioStateInit = true;
				_lastRadioEnabled = speakerRadioOn;
				_lastRadioChannelTenths = speakerChannel;
			}
			else
			{
				if ( speakerRadioOn != _lastRadioEnabled )
				{
					_lastRadioEnabled = speakerRadioOn;
					if ( speakerAlive && hasWalkie )
						PlayRadioBeep3D( speakerEyePos, start: speakerRadioOn );
				}
				if ( speakerChannel != _lastRadioChannelTenths )
				{
					_lastRadioChannelTenths = speakerChannel;
					if ( speakerAlive && hasWalkie )
						PlayRadioTune3D( speakerEyePos );
				}
			}
		}

		bool usingRadio = livingCanSpeak && !submerged && !isFmStation
			&& ply.Inventory?.ActiveWeaponId == "weapon_walkie_talkie"
			&& speakerRadioOn;

		Vector3 listenerPos = localPly.IsValid()
			? localPly.GetEyeTransform().Position
			: (Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : speakerEyePos);
		float listenerDist = isLocal ? 0f : listenerPos.Distance( speakerEyePos );

		// Match local listener walkie-talkie channel for global relay (4 km max range, blocked on 97.5 MHz FM)
		bool radioLink = usingRadio && !isLocal && localAlive && !localOtrub
			&& localData.IsValid() && localData.RadioEnabled
			&& localData.RadioChannelTenths == speakerChannel
			&& localPly.Inventory?.HasWeapon( "weapon_walkie_talkie" ) == true
			&& listenerDist <= MaxRadioRange;

		// Built-in global non-3D team radio between living Combine players (sh_combine.lua:773-805)
		bool combineRadio = livingCanSpeak && !submerged && !isLocal && localAlive && !localOtrub
			&& ply.PlayerClass == ZPlayerClassId.Combine
			&& localPly.PlayerClass == ZPlayerClassId.Combine;

		bool whispering = ply.NetInputWalk && !usingRadio;
		float proxDist = whispering ? WhisperProximityDistance : NormalProximityDistance;
		bool isSpatial = !radioLink && !combineRadio;

		_voice.WorldspacePlayback = isSpatial;
		_voice.Distance = proxDist;
		_voice.Falloff = whispering ? WhisperFalloff : ProximityFalloff;
		_voice.AllowTransmit = livingCanSpeak && !localTyping;
		_voice.IsRadioOrGlobal = usingRadio || (livingCanSpeak && ply.PlayerClass == ZPlayerClassId.Combine);
		_voice.MaxHearDistance = proxDist;

		float vol = (livingCanSpeak && !localTyping) ? 1f : 0f;
		if ( vol > 0f )
		{
			// Unconscious listener hears zero proximity/radio voices (sv_comunication.lua:25-44)
			if ( !isLocal && localOtrub )
			{
				vol = 0f;
			}
			// Hard spatial proximity distance cutoff (prevents distant bleed across the map)
			else if ( !isLocal && isSpatial && listenerDist > proxDist + 64f )
			{
				vol = 0f;
			}
			else
			{
				// Gas mask / ballistic mask / welding mask voice muffling (sh_armorstuff.lua voice_change)
				if ( ply.Armor?.HasGasMask == true || ply.Armor?.Face is { HidesIdentity: true } )
					vol *= 0.65f;

				// Wall occlusion for proximity 3D voice (cl_utility.lua:691-697)
				if ( !isLocal && isSpatial )
				{
					if ( now >= _nextOcclTrace || _nextOcclTrace > now + 2f )
					{
						_nextOcclTrace = now + 0.25f;
						var tr = Scene.Trace.Ray( listenerPos, speakerEyePos )
							.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" )
							.Run();
						_wallOccluded = tr.Hit;
					}
				}
				else
				{
					_wallOccluded = false;
				}

				// Underwater vs wall occlusion: never multiply 0.25 * 0.5 (cl_utility.lua:697)
				if ( submerged )
					vol *= 0.25f;
				else if ( _wallOccluded )
					vol *= 0.48f;

				// Gentle long-range VHF radio attenuation across 4 km
				if ( radioLink && listenerDist > 8000f )
					vol *= ZMath.Remap( listenerDist, 8000f, MaxRadioRange, 1f, 0.55f );
			}
		}
		else
		{
			_wallOccluded = false;
		}

		// Client per-player mute / volume / MuteAll / MuteSpectators (cl_init.lua:369-591)
		if ( !isLocal && vol > 0f && !Application.IsDedicatedServer )
		{
			string ownerKey = ZVoiceMute.GetOwnerKey( ply );
			if ( ZVoiceMute.MuteAll
				|| (ZVoiceMute.MuteSpectators && (!speakerAlive || (speakerData.IsValid() && speakerData.IsSpectator)))
				|| ZVoiceMute.IsMuted( ownerKey ) )
			{
				vol = 0f;
			}
			else
			{
				vol *= ZVoiceMute.GetVolume( ownerKey );
			}
		}

		_voice.AllowHear = vol > 0.001f;
		_voice.Volume = vol;

		if ( isLocal && !Application.IsDedicatedServer )
		{
			if ( livingCanSpeak && !localTyping && (_voice.IsRecording || _voice.IsListening) )
			{
				LocalVoiceRadioMhz = speakerData.IsValid() ? speakerData.RadioMhz : 88.6f;
				LocalVoiceMode = usingRadio ? ZLocalVoiceMode.Radio
					: ply.PlayerClass == ZPlayerClassId.Combine ? ZLocalVoiceMode.Combine
					: whispering ? ZLocalVoiceMode.Whisper
					: ZLocalVoiceMode.Proximity;
			}
			else if ( LocalVoiceMode != ZLocalVoiceMode.Dead )
			{
				LocalVoiceMode = ZLocalVoiceMode.None;
			}
		}

		// Detect active radio speech for key-up / roger beeps, VHF bandpass DSP, static hiss, and 97.5 MHz FM station
		if ( !Application.IsDedicatedServer )
		{
			bool speakingNow = livingCanSpeak && !localTyping && (isLocal
				? _voice.IsRecording
				: (_voice.Amplitude > 0.004f && _voice.LastPlayed <= 0.35f));
			if ( _talkHoldUntil > now + 5f ) _talkHoldUntil = 0f;
			if ( speakingNow ) _talkHoldUntil = now + 0.35f;
			bool activeSpeech = livingCanSpeak && (speakingNow || now < _talkHoldUntil);
			bool radioTxActive = activeSpeech && (isLocal ? usingRadio : radioLink);

			if ( radioTxActive && !_wasRadioTx )
			{
				if ( isLocal ) BroadcastRadioBeepRpc( speakerEyePos, true );
				else PlayRadioBeep2D( true );
			}
			else if ( !radioTxActive && _wasRadioTx )
			{
				if ( isLocal ) BroadcastRadioBeepRpc( speakerEyePos, false );
				else PlayRadioBeep2D( false );
			}
			_wasRadioTx = radioTxActive;

			if ( !isLocal && radioLink && radioTxActive )
			{
				ZAudioDsp.NotifyRadioVoiceActive( 0.25f );
				float staticVol = ZMath.Remap( listenerDist, 500f, MaxRadioRange, 0.035f, 0.095f );
				UpdateRadioStatic( staticVol );
			}
			else
			{
				StopRadioStatic( 0.12f );
			}

			// 97.5 MHz receive-only FM radio station on local walkie-talkie (weapon_walkie_talkie.lua:58-60, 303-320)
			if ( isLocal )
			{
				bool fmActive = speakerAlive && !org.Otrub && !submerged && hasWalkie && speakerRadioOn && isFmStation;
				TickFmStation( fmActive, speakerEyePos, now );
			}
		}

		bool hostSpeaking = isLocal ? _voice.IsRecording : (_voice.Amplitude > 0.005f && _voice.LastPlayed <= 0.25f);
		if ( Networking.IsHost && livingCanSpeak && hostSpeaking && (org.Jaw >= 0.8f || org.JawDislocation) && now >= _nextJawPain )
		{
			_nextJawPain = now + 1f;
			org.PainAdd += 2f;
		}
	}

	private void TickFmStation( bool fmActive, Vector3 pos, float now )
	{
		if ( !fmActive )
		{
			StopFmStation( 0.15f );
			return;
		}

		if ( _nextFmEventAt <= 0f || _nextFmEventAt > now + 220f )
			_nextFmEventAt = now + Game.Random.Float( 125f, 165f );

		if ( now >= _nextFmEventAt )
		{
			PlayRadioBeep2D( true );
			_nextFmEventAt = now + Game.Random.Float( 125f, 165f );
			_pendingFmPlayAt = now + 0.5f;
			_pendingFmClip = $"mount://gmod/sound/radiorandom/radio{Game.Random.Int( 1, 10 )}.wav.vsnd";
		}

		if ( _pendingFmPlayAt > 0f && now >= _pendingFmPlayAt )
		{
			_pendingFmPlayAt = 0f;
			if ( !string.IsNullOrEmpty( _pendingFmClip ) )
			{
				try { if ( _fmHandle.IsValid() ) _fmHandle.Stop( 0.1f ); } catch { }
				var sf = ZGModContent.TryGetSoundFile( _pendingFmClip );
				if ( sf is not null )
				{
					_fmHandle = Sound.PlayFile( sf );
					if ( _fmHandle.IsValid() )
					{
						var targetMixer = Mixer.FindMixerByName( "Voice" ) ?? Mixer.FindMixerByName( "UI" );
						if ( targetMixer is not null ) _fmHandle.TargetMixer = targetMixer;
						_fmHandle.ListenLocal = true;
						_fmHandle.Volume = 0.72f;
					}
				}
			}
		}

		if ( _fmHandle.IsValid() && !_fmHandle.Finished )
			ZAudioDsp.NotifyRadioVoiceActive( 0.25f );
	}

	private void StopFmStation( float fade )
	{
		try { if ( _fmHandle.IsValid() ) _fmHandle.Stop( fade ); } catch { }
		_fmHandle = null;
		_nextFmEventAt = 0f;
		_pendingFmPlayAt = 0f;
		_pendingFmClip = null;
	}

	private bool CheckSpeakerSubmerged( ZPlayer ply, float now )
	{
		if ( ply.Fake?.IsFaked != true && ply.GetComponent<MoveModeSwim>() is { WaterLevel: >= 0.85f } )
			return true;

		if ( now >= _nextWaterTrace || _nextWaterTrace > now + 2f )
		{
			_nextWaterTrace = now + 0.35f;
			var eyePos = ply.GetEyeTransform().Position;
			var tr = Scene.Trace.Sphere( 2f, eyePos, eyePos )
				.WithTag( "water" )
				.HitTriggersOnly()
				.Run();
			_headSubmerged = tr.Hit;
		}
		return _headSubmerged;
	}

	[Rpc.Broadcast]
	private void BroadcastRadioBeepRpc( Vector3 pos, bool start )
	{
		if ( Application.IsDedicatedServer ) return;
		PlayRadioBeep3D( pos, start );
	}

	private static void PlayRadioBeep3D( Vector3 pos, bool start )
	{
		if ( Application.IsDedicatedServer ) return;
		int idx = Game.Random.Int( 1, 8 );
		float pitch = start ? Game.Random.Float( 1.04f, 1.12f ) : Game.Random.Float( 0.92f, 0.98f );
		float vol = start ? 0.30f : 0.36f;
		string gmodBeep = $"mount://gmod/sound/radio/voip_end_transmit_beep_0{idx}.wav.vsnd";
		if ( ZGModContent.TryPlayMountedSound( gmodBeep, pos, vol, pitch, 650f ) )
			return;
		ZMath.PlaySound3D( ZSounds.RadioBeep, pos, vol, pitch );
	}

	/// <summary>Plays walkie-talkie TX/RX beep for radio text chat (weapon_walkie_talkie.lua:68, 110-118).</summary>
	public static void PlayRadioTextBeep( bool isLocal, Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( isLocal && pos != Vector3.Zero ) PlayRadioBeep3D( pos, false );
		else PlayRadioBeep2D( false );
	}

	private static void PlayRadioBeep2D( bool start )
	{
		if ( Application.IsDedicatedServer ) return;
		int idx = Game.Random.Int( 1, 8 );
		float pitch = start ? Game.Random.Float( 1.04f, 1.12f ) : Game.Random.Float( 0.92f, 0.98f );
		float vol = start ? 0.30f : 0.36f;
		string gmodBeep = $"mount://gmod/sound/radio/voip_end_transmit_beep_0{idx}.wav.vsnd";
		ZMath.PlayMountedUi( gmodBeep, vol, pitch, ZSounds.RadioBeep );
	}

	private static void PlayRadioTune3D( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		float pitch = Game.Random.Float( 0.95f, 1.05f );
		if ( ZGModContent.TryPlayMountedSound( "mount://gmod/sound/radiotune.mp3.vsnd", pos, 0.55f, pitch, 550f ) )
			return;
		ZMath.PlaySound3D( ZSounds.RadioBeep, pos, 0.25f, pitch );
	}

	private void UpdateRadioStatic( float vol )
	{
		if ( vol <= 0.005f )
		{
			StopRadioStatic( 0.12f );
			return;
		}
		if ( !_radioStaticHandle.IsValid() || _radioStaticHandle.Finished )
		{
			var targetMixer = Mixer.FindMixerByName( "Voice" ) ?? Mixer.FindMixerByName( "UI" );
			var sf = ZGModContent.TryGetSoundFile( "mount://gmod/sound/zcity/other/fallstatic.wav.vsnd" );
			if ( sf is not null )
			{
				_radioStaticHandle = Sound.PlayFile( sf );
				if ( _radioStaticHandle.IsValid() )
				{
					if ( targetMixer is not null ) _radioStaticHandle.TargetMixer = targetMixer;
					_radioStaticHandle.ListenLocal = true;
				}
			}
			else
			{
				// Subtle fallback radio hiss when GMod fallstatic.wav is unmounted
				_radioStaticHandle = targetMixer is not null
					? Sound.Play( ZSounds.SmokeHiss, targetMixer )
					: Sound.Play( ZSounds.SmokeHiss );
				if ( _radioStaticHandle.IsValid() )
					_radioStaticHandle.ListenLocal = true;
			}
		}
		if ( _radioStaticHandle.IsValid() )
		{
			_radioStaticHandle.Volume = ZGModContent.IsGModMounted ? vol : vol * 0.45f;
			_radioStaticHandle.Pitch = 1.85f;
		}
	}

	private void StopRadioStatic( float fade )
	{
		try { if ( _radioStaticHandle.IsValid() ) _radioStaticHandle.Stop( fade ); } catch { }
		_radioStaticHandle = null;
	}
}

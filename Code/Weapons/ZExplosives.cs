namespace ZCity;

/// <summary>
/// Scene-scoped networked audio broadcaster for ballistics and explosives (zero static Scene/GameObject refs).
/// Stays alive in the Scene so destroying a grenade/rocket/mine on the detonation frame never drops its broadcast RPC!
/// </summary>
public sealed class ZBallisticsAudioHub : Component
{
	private static readonly string[] GrenadeDetonateSounds =
	[
		"mount://gmod/sound/m67/m67_detonate_01.wav.vsnd",
		"mount://gmod/sound/m67/m67_detonate_02.wav.vsnd",
		"mount://gmod/sound/m67/m67_detonate_03.wav.vsnd"
	];

	private static readonly string[] GrenadeDetonateFarSounds =
	[
		"mount://gmod/sound/m67/m67_detonate_far_dist_01.wav.vsnd",
		"mount://gmod/sound/m67/m67_detonate_far_dist_02.wav.vsnd",
		"mount://gmod/sound/m67/m67_detonate_far_dist_03.wav.vsnd"
	];

	private static readonly string[] IedDetonateSounds =
	[
		"mount://gmod/sound/ied/ied_detonate_01.wav.vsnd",
		"mount://gmod/sound/ied/ied_detonate_02.wav.vsnd",
		"mount://gmod/sound/ied/ied_detonate_03.wav.vsnd"
	];

	private static readonly string[] IedDetonateFarSounds =
	[
		"mount://gmod/sound/ied/ied_detonate_dist_01.wav.vsnd",
		"mount://gmod/sound/ied/ied_detonate_dist_02.wav.vsnd",
		"mount://gmod/sound/ied/ied_detonate_dist_03.wav.vsnd"
	];

	private static readonly string[] DebrisSprinkleSounds =
	[
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave01.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave02.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave03.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave04.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave05.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave06.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave07.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave09.wav.vsnd",
		"mount://gmod/sound/explosion_debris/interior/explosion_debris_sprinkle_interior_wave010.wav.vsnd"
	];

	private static readonly string[] GrenadeBounceSounds =
	[
		"mount://gmod/sound/physics/metal/metal_grenade_impact_hard1.wav.vsnd",
		"mount://gmod/sound/physics/metal/metal_grenade_impact_hard2.wav.vsnd",
		"mount://gmod/sound/physics/metal/metal_grenade_impact_hard3.wav.vsnd"
	];

	private static readonly string[] ToolboxSounds =
	[
		"mount://gmod/sound/snds_jack_gmod/toolbox1.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/toolbox2.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/toolbox3.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/toolbox4.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/toolbox5.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/toolbox6.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/toolbox7.wav.vsnd"
	];

	private static readonly string[] SnowballImpactSounds =
	[
		"mount://gmod/sound/weapons/snowball/snowball_impact01.wav.vsnd",
		"mount://gmod/sound/weapons/snowball/snowball_impact02.wav.vsnd"
	];

	private static readonly string[] BugbaitImpactSounds =
	[
		"mount://gmod/sound/weapons/bugbait/bugbait_impact1.wav.vsnd",
		"mount://gmod/sound/weapons/bugbait/bugbait_impact3.wav.vsnd"
	];

	public static ZBallisticsAudioHub GetOrCreate( Scene scene )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var hub = scene.GetAllComponents<ZBallisticsAudioHub>().FirstOrDefault( h => h.IsValid() );
		if ( hub.IsValid() ) return hub;

		var go = new GameObject( true, "ZBallisticsAudioHub" );
		go.Tags.Add( "effect" );
		hub = go.AddComponent<ZBallisticsAudioHub>();
		go.NetworkSpawn( true, null );
		return hub;
	}

	private Vector3 GetLocalListenerPos()
	{
		var cam = Scene?.Camera;
		if ( cam.IsValid() ) return cam.WorldPosition;
		var ply = ZPlayer.Local;
		if ( ply.IsValid() ) return ply.GetEyeTransform().Position;
		return Vector3.Zero;
	}

	private async Task RunDelayedClientAsync( float delay, Action action )
	{
		if ( delay > 0.005f )
			await Task.DelaySeconds( delay );
		if ( !IsValid || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		action();
	}

	[Rpc.Broadcast]
	public void BroadcastSound3DRpc( Vector3 pos, string soundId, float vol, float pitch )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( soundId ) ) return;
		ZMath.PlaySound3D( soundId, pos, vol, pitch );
	}

	[Rpc.Broadcast]
	public void BroadcastAdminDebugTraceRpc( Vector3 start, Vector3 end, Vector3 muzzleOrigin, int kind, string label, bool showMuzzle )
	{
		if ( Application.IsDedicatedServer || !ZGameManager.IsAdminUiAllowed() || !ZConVars.DebugBallistics ) return;
		ZHostDebugOverlay.RecordLocalTrace( start, end, muzzleOrigin, (ZDebugTraceKind)kind, label, showMuzzle );
	}

	[Rpc.Broadcast]
	public void BroadcastAdminLagCompGhostRpc( Vector3 center, Vector3 halfSize, Rotation rot, Vector3 headPos, float headRadius, Vector3 livePos, float rewindMs, string label )
	{
		if ( Application.IsDedicatedServer || !ZGameManager.IsAdminUiAllowed() || !ZConVars.DebugBallistics ) return;
		ZHostDebugOverlay.RecordLocalLagCompGhost( center, halfSize, rot, headPos, headRadius, livePos, rewindMs, label );
	}

	[Rpc.Broadcast]
	public void BroadcastBulletWorldImpactRpc( Vector3 pos, Vector3 normal, string hitFx, string decalFx, string hitSnd, float sndVol, float sndPitch, bool isMetal, Guid decalParentId, ulong skipShooterSteamId )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		bool skipPredicted = skipShooterSteamId != 0 && ZGameManager.GetLocalClientSteamId() == skipShooterSteamId;
		if ( !skipPredicted )
		{
			if ( !string.IsNullOrEmpty( hitSnd ) && sndVol > 0.001f )
				ZMath.PlaySound3D( hitSnd, pos, sndVol, sndPitch );
			if ( !string.IsNullOrEmpty( hitFx ) )
				ZBloodSystem.SpawnPrefabFx( Scene, hitFx, pos, ZBallistics.SafeLookAt( normal ), 2.5f, 0.75f, null );
			if ( isMetal )
				ZBloodSystem.SpawnSparkBurst( Scene, pos + normal * 0.5f, ZBallistics.SafeLookAt( normal ), 0.65f, false, 0.65f );
		}
		// Authoritative persistent bullet hole decal always lands cleanly on world/moving doors for all clients
		if ( !string.IsNullOrEmpty( decalFx ) )
		{
			var parentGo = decalParentId != Guid.Empty ? Scene.Directory.FindByGuid( decalParentId ) : null;
			ZBloodSystem.SpawnPrefabFx( Scene, decalFx, pos + normal * 0.3f, ZBallistics.SafeLookAt( -normal ), 45f, 0.75f, parentGo );
		}
	}

	[Rpc.Broadcast]
	public void BroadcastMountedSoundRpc( Vector3 pos, string mountedPath, string fallbackId, float vol, float pitch, float dist )
	{
		if ( Application.IsDedicatedServer ) return;
		bool played = !string.IsNullOrEmpty( mountedPath ) && ZGModContent.TryPlayMountedSound( mountedPath, pos, vol, pitch, dist );
		if ( !played && !string.IsNullOrEmpty( fallbackId ) )
			ZMath.PlaySound3D( fallbackId, pos, vol, pitch );
	}

	[Rpc.Broadcast]
	public void BroadcastMountedPoolRpc( Vector3 pos, string poolKey, float vol, float pitch, float dist )
	{
		if ( Application.IsDedicatedServer ) return;
		string[] pool = poolKey switch
		{
			"ricochet" => ZGModAssets.Ricochets,
			"grenade_bounce" => GrenadeBounceSounds,
			"toolbox" => ToolboxSounds,
			"snowball" => SnowballImpactSounds,
			"bugbait" => BugbaitImpactSounds,
			"debris" => DebrisSprinkleSounds,
			_ => null
		};
		bool played = pool is not null && ZGModContent.PlayRandomMountedSound( pool, pos, vol, pitch, dist );
		if ( !played )
		{
			string fallback = poolKey switch
			{
				"grenade_bounce" or "ricochet" => ZSounds.ImpactMetal,
				"toolbox" => ZSounds.GunFoley,
				"snowball" => ZSounds.ImpactConcrete,
				"bugbait" => ZSounds.MeleeFlesh,
				_ => ZSounds.ImpactConcrete
			};
			ZMath.PlaySound3D( fallback, pos, vol, pitch );
		}
	}

	[Rpc.Broadcast]
	public void BroadcastDistantCrackRpc( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		float delay = Math.Clamp( GetLocalListenerPos().Distance( pos ) / 17836f, 0f, 1.5f );
		_ = RunDelayedClientAsync( delay, () =>
		{
			ZGModContent.PlayRandomMountedSound( ZGModAssets.DistantCracks, pos, 0.6f, Game.Random.Float( 0.94f, 1.06f ), 9000f );
		} );
	}

	[Rpc.Broadcast]
	public void BroadcastExplosionAudioRpc( Vector3 pos, string kind, bool underwater, float blastRadius )
	{
		if ( Application.IsDedicatedServer ) return;
		float safeRadius = MathF.Max( blastRadius, 120f );
		float dist = GetLocalListenerPos().Distance( pos );
		float travelDelay = Math.Clamp( dist / 17836f, 0f, 1.8f );

		_ = RunDelayedClientAsync( travelDelay, () =>
		{
			// Sub-bass chest thump + pressure concussion DSP wave (ZAudioDsp #393/#394)
			float kindGain = kind is "rpg" or "c4" or "ied" or "barrel" ? 1.25f : 1.0f;
			float punchIntensity = Math.Clamp( kindGain * Math.Clamp( safeRadius / 300f, 0.75f, 1.45f ), 0.75f, 1.65f );
			ZAudioDsp.TriggerExplosionAudioPunch( pos, safeRadius, punchIntensity, underwater );

			bool playedNear = false;
			if ( underwater )
			{
				string waterPath = kind is "ied" or "claymore" or "slam" or "c4" or "barrel" or "rpg"
					? "mount://gmod/sound/iedins/water/ied_water_detonate_01.wav.vsnd"
					: "mount://gmod/sound/m67/water/m67_water_detonate_01.wav.vsnd";
				playedNear = ZGModContent.TryPlayMountedSound( waterPath, pos, 1f, Game.Random.Float( 0.92f, 1.05f ), 4200f );
			}
			else if ( kind == "rpg" )
			{
				playedNear = ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_bigsplodeclose.wav.vsnd", pos, 1f, Game.Random.Float( 0.94f, 1.04f ), 5200f );
				ZGModContent.TryPlayMountedSound( "mount://gmod/sound/mortar_strike_far_dist_03.wav.vsnd", pos, 0.95f, Game.Random.Float( 0.95f, 1.05f ), 9500f );
			}
			else if ( kind == "breach" )
			{
				playedNear = ZGModContent.PlayRandomMountedSound( GrenadeDetonateSounds, pos, 1f, Game.Random.Float( 0.95f, 1.05f ), 4200f );
				ZGModContent.PlayRandomMountedSound( GrenadeDetonateFarSounds, pos, 0.9f, 1f, 8000f );
				ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_hmcd_explosion_debris.mp3.vsnd", pos, 0.85f, Game.Random.Float( 0.9f, 1.1f ), 3200f );
				ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_hmcd_debris.mp3.vsnd", pos, 0.8f, Game.Random.Float( 0.9f, 1.1f ), 3200f );
			}
			else if ( kind is "ied" or "claymore" or "slam" or "c4" or "barrel" )
			{
				playedNear = ZGModContent.PlayRandomMountedSound( IedDetonateSounds, pos, 1f, Game.Random.Float( 0.92f, 1.05f ), 4500f );
				ZGModContent.PlayRandomMountedSound( IedDetonateFarSounds, pos, 0.92f, Game.Random.Float( 0.95f, 1.05f ), 9000f );
			}
			else
			{
				playedNear = ZGModContent.PlayRandomMountedSound( GrenadeDetonateSounds, pos, 1f, Game.Random.Float( 0.94f, 1.06f ), 4000f );
				ZGModContent.PlayRandomMountedSound( GrenadeDetonateFarSounds, pos, 0.9f, Game.Random.Float( 0.95f, 1.05f ), 8500f );
			}

			if ( !playedNear )
				ZMath.PlaySound3D( ZSounds.Explosion, pos, 1f, Game.Random.Float( 0.94f, 1.04f ) );

			// +0.05s & +0.10s deep sub-bass body punch across ALL surface blasts (ent_hg_grenade/init.lua:235-252)
			if ( !underwater )
			{
				string bassPath = kind is "ied" or "claymore" or "slam" or "c4" or "barrel" or "rpg" or "breach"
					? "mount://gmod/sound/snd_jack_bigsplodeclose.wav.vsnd"
					: "mount://gmod/sound/snd_jack_fragsplodeclose.wav.vsnd";
				_ = RunDelayedClientAsync( 0.05f, () =>
				{
					ZGModContent.TryPlayMountedSound( bassPath, pos, 0.95f, Game.Random.Float( 0.65f, 0.72f ), 3800f );
				} );
				_ = RunDelayedClientAsync( 0.10f, () =>
				{
					ZGModContent.TryPlayMountedSound( bassPath, pos, 0.90f, Game.Random.Float( 0.58f, 0.63f ), 3600f );
				} );

				// 3-ray ceiling check for authentic 3-wave interior debris rain vs outdoor rubble sprinkle (init.lua:173-190, 252-266)
				int ceilingHits = 0;
				if ( Scene.IsValid() )
				{
					Vector3[] upRays =
					[
						Vector3.Up,
						(Vector3.Up + Vector3.Right * 0.38f).Normal,
						(Vector3.Up - Vector3.Forward * 0.38f).Normal
					];
					foreach ( var uDir in upRays )
					{
						var ctr = Scene.Trace.Ray( pos + Vector3.Up * 8f, pos + Vector3.Up * 8f + uDir * 700f )
							.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
							.Run();
						if ( ctr.Hit && !(ctr.Surface?.ResourceName?.ToLowerInvariant().Contains( "sky" ) ?? false) )
							ceilingHits++;
					}
				}

				if ( ceilingHits >= 2 )
				{
					_ = RunDelayedClientAsync( 0.15f, () => ZGModContent.PlayRandomMountedSound( DebrisSprinkleSounds, pos, 0.74f, Game.Random.Float( 0.92f, 1.08f ), 2400f ) );
					_ = RunDelayedClientAsync( 0.30f, () => ZGModContent.PlayRandomMountedSound( DebrisSprinkleSounds, pos, 0.60f, Game.Random.Float( 0.90f, 1.06f ), 2200f ) );
					_ = RunDelayedClientAsync( 0.45f, () => ZGModContent.PlayRandomMountedSound( DebrisSprinkleSounds, pos, 0.48f, Game.Random.Float( 0.88f, 1.04f ), 2000f ) );
				}
				else
				{
					_ = RunDelayedClientAsync( 0.32f, () => ZGModContent.PlayRandomMountedSound( DebrisSprinkleSounds, pos, 0.46f, Game.Random.Float( 0.92f, 1.08f ), 2200f ) );
				}
			}
		} );
	}

	/// <summary>
	/// Broadcasts the multi-layer Tarkov/Z-City procedural explosion VFX via ZBloodSystem.SpawnExplosionVfx
	/// (zero explosion_med.prefab, zero RadiusDamage, zero SoundBoxComponent leak, PointLight.Shadows ALWAYS false,
	/// ring-buffer capped in ZBloodSystem._fx).
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastExplosionVfxRpc( Vector3 pos, Vector3 blastDir, float radius, bool ignite, bool underwater, bool isFlashbang )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnExplosionVfx( Scene, pos, blastDir, radius, ignite, underwater, isFlashbang );
	}

	/// <summary>
	/// Broadcasts a persistent ground/wall scorch decal via ZBloodSystem.SpawnScorchDecal (NO 1-second TemporaryEffect).
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastScorchDecalRpc( Vector3 pos, Vector3 normal, float worldDiameter, float lifetime, Guid parentId )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var parentGo = parentId != Guid.Empty ? Scene.Directory.FindByGuid( parentId ) : null;
		ZBloodSystem.SpawnScorchDecal( Scene, pos, normal, worldDiameter, lifetime, parentGo );
	}

	/// <summary>
	/// Broadcasts a core-texture directional spark burst (replaces addons/content sparks_light / sparks_heavy prefabs).
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastSparkBurstRpc( Vector3 pos, Rotation rot, float scale, bool heavy, float lifetime )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnSparkBurst( Scene, pos, rot, scale, heavy, lifetime );
	}

	/// <summary>
	/// Broadcasts a radial orange-gold flame splash (Molotov shatter/incendiary) or directional backblast cone (RPG)
	/// using core-texture ZBloodSystem.SpawnFlameSplash (zero addons/content blue blowtorch jet).
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastFlameSplashRpc( Vector3 pos, Rotation rot, float scale, float lifetime, bool directional )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnFlameSplash( Scene, pos, rot, scale, lifetime, directional );
	}

	/// <summary>
	/// Broadcasts a tinted core-texture puff burst (snowball white powder, bugbait green pheropod mist, CO2).
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastPuffVfxRpc( Vector3 pos, Vector3 normal, Color tint, float scale, float lifetime )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnPuffVfx( Scene, pos, normal, tint, scale, lifetime );
	}

	/// <summary>
	/// Broadcasts a bone-tracked arterial blood squirt (fixes #451 #8 floating mid-air headshot fountains).
	/// Falls back to the nearest freshly spawned ZCorpse if the lethal shot killed the target player.
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastBoneBloodSquirtRpc( Guid targetPlayerId, string boneName, Vector3 pos, Vector3 dir, int ticks, bool arterial )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		SkinnedModelRenderer targetSmr = null;
		if ( targetPlayerId != Guid.Empty )
		{
			var targetGo = Scene.Directory.FindByGuid( targetPlayerId );
			var ply = targetGo?.GetComponent<ZPlayer>();
			if ( ply.IsValid() && ply.Organism?.Alive == true )
				targetSmr = ply.ActiveVisualRenderer;
		}
		if ( !targetSmr.IsValid() )
		{
			// If victim died on this shot, bind to the nearest freshly spawned corpse within 64 HU
			ZCorpse nearest = null;
			float bestSq = 64f * 64f;
			var corpses = ZCorpse.GetAllInScene( Scene );
			for ( int ci = 0; ci < corpses.Count; ci++ )
			{
				var c = corpses[ci];
				if ( !c.IsValid() ) continue;
				float sq = c.GetCenter().DistanceSquared( pos );
				if ( sq < bestSq ) { bestSq = sq; nearest = c; }
			}
			targetSmr = nearest?.Renderer ?? nearest?.GetComponentInChildren<SkinnedModelRenderer>();
		}
		ZBloodSystem.StartBloodSquirt( Scene, pos, dir, ticks, arterial, targetSmr, boneName );
	}

	[Rpc.Broadcast]
	public void BroadcastFlashbangAudioRpc( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		float delay = Math.Clamp( GetLocalListenerPos().Distance( pos ) / 17836f, 0f, 1.5f );
		_ = RunDelayedClientAsync( delay, () =>
		{
			bool any = false;
			any |= ZGModContent.TryPlayMountedSound( "mount://gmod/sound/grenades/grenade_flash_start_indoor_distant.wav.vsnd", pos, 0.9f, Game.Random.Float( 0.96f, 1.04f ), 4500f );
			any |= ZGModContent.TryPlayMountedSound( "mount://gmod/sound/grenades/grenade_flash_start_outdoor_distant.wav.vsnd", pos, 0.95f, Game.Random.Float( 0.96f, 1.04f ), 6500f );
			any |= ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_fireworkpop5.wav.vsnd", pos, 1f, Game.Random.Float( 1.0f, 1.1f ), 3200f );
			if ( !any )
				ZMath.PlaySound3D( ZSounds.Flashbang, pos, 1f, 1f );

			_ = RunDelayedClientAsync( 0.05f, () =>
			{
				if ( !ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_fireworksplodeclose.wav.vsnd", pos, 0.9f, 0.65f, 2800f ) )
					ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_fireworksplodefar.wav.vsnd", pos, 0.85f, 0.65f, 5500f );
			} );
		} );
	}

	[Rpc.Broadcast]
	public void BroadcastMolotovShatterRpc( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		bool shattered = ZGModContent.TryPlayMountedSound( "mount://gmod/sound/weapons/molotov/molotov_detonate.wav.vsnd", pos, 1f, Game.Random.Float( 0.95f, 1.05f ), 2600f );
		if ( !shattered )
			ZMath.PlaySound3D( ZSounds.MolotovBreak, pos, 1f, 1f );

		_ = RunDelayedClientAsync( 0.05f, () =>
		{
			ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_firebomb.wav.vsnd", pos, 0.92f, Game.Random.Float( 0.94f, 1.06f ), 3200f );
		} );
	}

	/// <summary>
	/// Broadcasts prefab VFX/decals to host + all remote clients (fixes #216 host-only VFX and #427 #5 / #428 #2
	/// 1-second vanishing door/prop decals by routing parented decals through ZBloodSystem.SpawnPrefabFx sanitization!).
	/// </summary>
	[Rpc.Broadcast]
	public void BroadcastPrefabFxRpc( string prefabPath, Vector3 pos, Rotation rot, float lifetime, float scale, Guid parentId )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || string.IsNullOrEmpty( prefabPath ) ) return;
		var parentGo = parentId != Guid.Empty ? Scene.Directory.FindByGuid( parentId ) : null;
		ZBloodSystem.SpawnPrefabFx( Scene, prefabPath, pos, rot, lifetime, scale, parentGo );
	}

	/// <summary>
	/// Spawns core-texture low-buoyancy smoke plume (zero addons/content dependency, zero +500 sky-rocket lift,
	/// zero 280x overdraw bomb!). Used by ZFireZone dark smoke plumes and ZCyanideCloud low-sinking vapor.
	/// </summary>
	internal static void SpawnLowBillowSmokeFx( Scene scene, Vector3 pos, float scale, Color? tint = null, float liftZ = 32f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return;
		var vel = new Vector3( Game.Random.Float( -16f, 16f ), Game.Random.Float( -16f, 16f ), liftZ );
		ZBloodSystem.SpawnSmokePlume( scene, pos, vel, scale, 4.5f, tint, directional: false );
	}

	internal static Guid GetMovableDecalParentId( GameObject hitGo, PhysicsBody body )
	{
		if ( !hitGo.IsValid() ) return Guid.Empty;
		if ( hitGo.GetComponentInParent<ZDoor>().IsValid() ) return hitGo.Id;
		if ( body is not null && body.BodyType == PhysicsBodyType.Dynamic && !hitGo.Tags.Has( "player" ) && !hitGo.Tags.Has( "ragdoll" ) )
			return hitGo.Id;
		return Guid.Empty;
	}

	/// <summary>Client-side helper for starting/maintaining a looping 3D mounted sound with Game-mixer DSP fallback (#450 #5).</summary>
	internal static SoundHandle EnsureClientLoop( SoundHandle current, string mountedPath, string fallbackEvent, Vector3 pos, float vol, float pitch, float dist )
	{
		if ( Application.IsDedicatedServer ) return current;
		if ( current.IsValid() && current.IsPlaying )
		{
			current.Position = pos;
			current.Volume = Math.Clamp( vol, 0f, 2f );
			current.Pitch = Math.Clamp( pitch, 0.1f, 3f );
			return current;
		}

		var gameMixer = Sandbox.Audio.Mixer.FindMixerByName( "Game" );

		if ( !string.IsNullOrEmpty( mountedPath ) )
		{
			var sf = ZGModContent.TryGetSoundFile( mountedPath );
			if ( sf is not null && sf.IsValid )
			{
				var h = Sound.PlayFile( sf );
				if ( h.IsValid() )
				{
					if ( gameMixer is not null ) h.TargetMixer = gameMixer;
					h.Position = pos;
					h.ListenLocal = false;
					h.Distance = MathF.Max( 120f, dist );
					h.MinDistance = Math.Clamp( h.Distance * 0.055f, 40f, 180f );
					h.FalloffMode = SoundFalloffMode.Physical;
					h.Volume = Math.Clamp( vol, 0f, 2f );
					h.Pitch = Math.Clamp( pitch, 0.1f, 3f );
					return h;
				}
			}
		}

		if ( !string.IsNullOrEmpty( fallbackEvent ) )
		{
			var h = Sound.Play( fallbackEvent, pos );
			if ( h.IsValid() )
			{
				if ( gameMixer is not null ) h.TargetMixer = gameMixer;
				h.Volume = Math.Clamp( vol, 0f, 2f );
				h.Pitch = Math.Clamp( pitch, 0.1f, 3f );
				return h;
			}
		}
		return current;
	}
}

public enum ZIedPayloadKind
{
	Standard,
	Shrapnel,
	Fire
}

public static partial class ZBlastUtil
{
	internal static void ApplyMountedModel( ModelRenderer mr, string mountPath, string fallbackPath, Color fallbackTint, float mountedScale = 1f, float fallbackScale = 1f )
	{
		if ( !mr.IsValid() ) return;
		var go = mr.GameObject;
		var resolved = ZGModContent.ResolvePath( mountPath );
		var mdl = ZGModContent.GetModelOrFallback( resolved, fallbackPath, loaded =>
		{
			if ( mr.IsValid() && loaded is not null )
			{
				mr.Model = loaded;
				mr.Tint = Color.White;
				if ( go.IsValid() ) go.WorldScale = mountedScale;
				ZGModContent.FixMissingMaterials( mr );
			}
		}, out bool isMounted );

		if ( isMounted && mdl is not null )
		{
			mr.Model = mdl;
			mr.Tint = Color.White;
			if ( go.IsValid() ) go.WorldScale = mountedScale;
			ZGModContent.FixMissingMaterials( mr );
		}
		else
		{
			mr.Model = mdl ?? Model.Load( fallbackPath );
			mr.Tint = fallbackTint;
			if ( go.IsValid() ) go.WorldScale = fallbackScale;
		}
	}

	internal static bool IsPositionInWater( Scene scene, Vector3 pos )
	{
		if ( !scene.IsValid() ) return false;
		return scene.Trace.Sphere( 4f, pos, pos ).WithTag( "water" ).HitTriggersOnly().Run().Hit
			|| scene.Trace.Sphere( 4f, pos, pos ).WithTag( "water" ).Run().Hit;
	}

	/// <summary>
	/// Renders a mounted/bundled projectile model on a client-local (NetworkMode.Never) SkinnedModelRenderer child
	/// with UseAnimGraph = false and LocalPosition = -tightBounds.Center * scale so skinned and off-origin
	/// grenade models spin cleanly around their physics collider center with safe local material calibration.
	/// </summary>
	internal static void ApplyCenteredVisualChild(
		Component owner,
		ref GameObject visualGo,
		ref SkinnedModelRenderer visualMr,
		string mountPath,
		string fallbackPath,
		Color fallbackTint,
		string weaponId = null,
		float mountedScale = 1f,
		float fallbackScale = 1f )
	{
		if ( Application.IsDedicatedServer || !owner.IsValid() || !owner.GameObject.IsValid() ) return;
		var rootGo = owner.GameObject;
		rootGo.WorldScale = Vector3.One;

		if ( !visualMr.IsValid() )
		{
			GameObject existing = null;
			var children = rootGo.Children;
			for ( int i = 0; i < children.Count; i++ )
			{
				var c = children[i];
				if ( c.IsValid() && c.Name == "VisualChild" ) { existing = c; break; }
			}
			if ( existing.IsValid() )
			{
				visualGo = existing;
				visualMr = existing.GetComponent<SkinnedModelRenderer>() ?? existing.AddComponent<SkinnedModelRenderer>();
			}
			else
			{
				visualGo = new GameObject( true, "VisualChild" )
				{
					Parent = rootGo,
					NetworkMode = NetworkMode.Never,
					LocalPosition = Vector3.Zero,
					LocalRotation = Rotation.Identity,
					LocalScale = Vector3.One
				};
				visualGo.Tags.Add( "effect" );
				visualMr = visualGo.AddComponent<SkinnedModelRenderer>();
			}
			visualMr.UseAnimGraph = false;
		}

		var capVisGo = visualGo;
		var capVisMr = visualMr;
		void ApplyModel( Model m, bool isMounted )
		{
			if ( !owner.IsValid() || !capVisGo.IsValid() || !capVisMr.IsValid() || m is null ) return;
			capVisMr.MaterialOverride = null;
			capVisMr.Model = m;
			capVisMr.Tint = isMounted ? Color.White : fallbackTint;

			var tb = ZGModContent.GetTightVertexBounds( m );
			if ( tb.Size.LengthSquared < 0.01f ) tb = m.Bounds;
			float sc = isMounted ? mountedScale : fallbackScale;
			capVisGo.LocalScale = sc;
			capVisGo.LocalRotation = Rotation.Identity;
			capVisGo.LocalPosition = -tb.Center * sc;

			if ( isMounted )
			{
				var asset = !string.IsNullOrEmpty( weaponId ) ? ZGModContent.GetWeaponAsset( weaponId ) : null;
				if ( asset is not null )
					ZGModContent.ApplyWeaponVisuals( capVisMr, asset, applyBodyGroups: true );
				else
				{
					capVisMr.ClearMaterialOverrides();
					ZGModContent.FixMissingMaterials( capVisMr, false, isWeapon: true );
				}
			}
			else
			{
				capVisMr.ClearMaterialOverrides();
			}
		}

		var resolved = ZGModContent.ResolvePath( mountPath );
		var mdl = ZGModContent.GetModelOrFallback( resolved, fallbackPath, loaded =>
		{
			if ( loaded is not null ) ApplyModel( loaded, isMounted: true );
		}, out bool isMounted );

		if ( isMounted && mdl is not null )
			ApplyModel( mdl, isMounted: true );
		else
			ApplyModel( mdl ?? Model.Load( fallbackPath ), isMounted: false );
	}
}

public sealed partial class ZThrownGrenade : Component, Component.ICollisionListener, Component.IDamageable
{
	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public bool IsSmoking { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsBurningFlight { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsTripwireTrap { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 TripwireAnchor { get; set; }
	public float DetonateAt { get; set; }
	public GameObject Attacker { get; set; }

	private bool _detonated;
	private bool _dudded;
	private float _dudExpireAt;
	private float _spawnedAt;
	private float _nextBounceSound;
	private float _nextTickEffect;
	private float _smokeEndAt;
	private float _smokeDestroyAt;
	private bool _tripTripped;
	private Vector3 _tripOrigin;
	private bool _modelApplied;
	private GameObject _visualGo;
	private SkinnedModelRenderer _visualMr;
	private string _appliedWeaponId = "";
	private int _appliedMountGen = -1;
	private SoundHandle _loopSound;
	private GameObject _smokeEmitter;
	private LineRenderer _trailLine;
	private List<Vector3> _trailPoints;
	private float _nextTrailSample;

	private void EnsureVisualApplied()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( WeaponId ) ) return;
		int gen = ZGModContent.IndexGeneration;
		bool weaponChanged = !string.Equals( _appliedWeaponId, WeaponId, StringComparison.OrdinalIgnoreCase );
		bool mountRefreshed = gen > 0 && _appliedMountGen != gen;
		bool missingVisual = !_visualMr.IsValid();
		if ( !weaponChanged && !mountRefreshed && !missingVisual ) return;

		_appliedWeaponId = WeaponId;
		if ( gen > 0 ) _appliedMountGen = gen;
		var def = ZWeaponDatabase.Get( WeaponId );
		ZBlastUtil.ApplyCenteredVisualChild(
			this, ref _visualGo, ref _visualMr,
			ZGModContent.ResolveWeaponDropModelPath( WeaponId ),
			def?.WorldModel ?? ZModels.W_Grenade,
			def?.Tint ?? Color.White,
			weaponId: WeaponId );
		_modelApplied = true;
	}

	protected override void OnStart()
	{
		_spawnedAt = Time.Now;
		EnsureVisualApplied();

		if ( !Application.IsDedicatedServer )
		{
			if ( WeaponId == "weapon_hg_hl2nade_tpik" )
			{
				_trailLine = GameObject.AddComponent<LineRenderer>();
				_trailLine.UseVectorPoints = true;
				_trailLine.Color = new Color( 1f, 0.14f, 0.1f, 0.75f );
				_trailLine.Width = 1.6f;
				_trailLine.Additive = true;
				_trailLine.Lighting = false;
				_trailLine.CastShadows = false;
				_trailPoints = new List<Vector3>( 14 ) { WorldPosition };
				_trailLine.VectorPoints = _trailPoints;
			}
			else if ( IsTripwireTrap )
			{
				_trailLine = GameObject.AddComponent<LineRenderer>();
				_trailLine.UseVectorPoints = true;
				_trailLine.Color = new Color( 0.25f, 0.25f, 0.25f, 0.75f );
				_trailLine.Width = 0.22f;
				_trailLine.Lighting = false;
				_trailLine.CastShadows = false;
				_trailLine.VectorPoints = [WorldPosition, TripwireAnchor];
			}
		}
	}

	private void CleanupClientEffects( bool duringDestroy = false )
	{
		if ( _loopSound.IsValid() )
		{
			_loopSound.Stop( 0.2f );
			_loopSound = null;
		}
		if ( _smokeEmitter.IsValid() )
		{
			if ( !duringDestroy && !GameObject.IsDestroyed && !_smokeEmitter.IsDestroyed && _smokeEmitter.Scene.IsValid() )
				ZBloodSystem.StopSmokeCloudEmitter( _smokeEmitter, 15f );
			_smokeEmitter = null;
		}
	}

	protected override void OnDisabled() => CleanupClientEffects( duringDestroy: true );

	protected override void OnDestroy()
	{
		CleanupClientEffects( duringDestroy: true );
		if ( _visualGo.IsValid() ) _visualGo.Destroy();
		_visualGo = null;
		_visualMr = null;
	}
	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}

	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}
	protected override void OnUpdate()
	{
		// Client-side continuous visuals & looping audio (HL2 red trail, tripwire cord, smoke 24s hiss, pipebomb fuse, molotov flight fire)
		if ( !Application.IsDedicatedServer && !_detonated )
		{
			EnsureVisualApplied();
			if ( IsSmoking )
			{
				_loopSound = ZBallisticsAudioHub.EnsureClientLoop( _loopSound, "mount://gmod/sound/snds_jack_gmod/flareburn.wav.vsnd", ZSounds.SmokeHiss, WorldPosition, 0.58f, 1.0f, 1600f );
				if ( !_smokeEmitter.IsValid() )
					_smokeEmitter = ZBloodSystem.CreateSmokeCloudEmitter( Scene, GameObject, Vector3.Up * 4f, 1.0f, new Color( 0.86f, 0.86f, 0.88f, 0.96f ), rate: 11.5f, liftZ: 7f, maxScale: 245f, denseBillow: true );
			}
			else if ( IsBurningFlight && WeaponId == "weapon_hg_pipebomb_tpik" )
			{
				_loopSound = ZBallisticsAudioHub.EnsureClientLoop( _loopSound, "mount://gmod/sound/snds_jack_gmod/flareburn.wav.vsnd", ZSounds.SmokeHiss, WorldPosition, 0.55f, 1.15f, 1400f );
				if ( Time.Now >= _nextTickEffect )
				{
					_nextTickEffect = Time.Now + 0.20f;
					ZBloodSystem.SpawnSparkBurst( Scene, WorldPosition + Vector3.Up * 3f, Rotation.Identity, 0.45f, heavy: false, lifetime: 0.45f );
				}
			}
			else if ( IsBurningFlight && WeaponId == "weapon_hg_molotov_tpik" )
			{
				_loopSound = ZBallisticsAudioHub.EnsureClientLoop( _loopSound, "mount://gmod/sound/ambient/fire/fire_small_loop1.wav.vsnd", ZSounds.FireLoop, WorldPosition, 0.48f, 1.05f, 1200f );
				if ( Time.Now >= _nextTickEffect )
				{
					_nextTickEffect = Time.Now + 0.12f;
					ZBloodSystem.SpawnFlameSplash( Scene, WorldPosition + Vector3.Up * 3f, Rotation.Identity, 0.28f, lifetime: 0.26f, directional: false );
				}
			}
			else if ( _loopSound.IsValid() )
			{
				_loopSound.Stop( 0.15f );
				_loopSound = null;
			}

			if ( !IsSmoking && _smokeEmitter.IsValid() )
			{
				ZBloodSystem.StopSmokeCloudEmitter( _smokeEmitter, 15f );
				_smokeEmitter = null;
			}

			if ( _trailLine.IsValid() )
			{
				if ( WeaponId == "weapon_hg_hl2nade_tpik" && _trailPoints is not null && Time.Now >= _nextTrailSample )
				{
					_nextTrailSample = Time.Now + 0.03f;
					_trailPoints.Add( WorldPosition );
					if ( _trailPoints.Count > 12 ) _trailPoints.RemoveAt( 0 );
					_trailLine.VectorPoints = [.. _trailPoints];
				}
				else if ( IsTripwireTrap )
				{
					_trailLine.VectorPoints = [WorldPosition, TripwireAnchor];
				}
				else if ( WeaponId != "weapon_hg_hl2nade_tpik" )
				{
					_trailLine.Enabled = false;
				}
			}
		}

		Server_OnUpdate();
	}
}

public sealed partial class ZPlacedExplosive : Component, Component.IDamageable, Component.ICollisionListener
{
	public static readonly HashSet<ZPlacedExplosive> All = new();
	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );
	protected override void OnDestroy() => All.Remove( this );

	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public bool IsArmed { get; set; }
	[Sync( SyncFlags.FromHost )] public bool MotionSensorEnabled { get; set; }
	public ZIedPayloadKind IedPayload { get; set; } = ZIedPayloadKind.Standard;
	public GameObject RiggedTarget { get; set; }
	public GameObject Attacker { get; set; }

	private float _spawnedAt;
	private float _armedAt;
	private float _nextBeep;
	private int _breachTicks;
	private float _pendingDetonateAt;
	private GameObject _pendingDetonator;
	private bool _detonated;
	private bool _modelApplied;
	private LineRenderer _slamLaser;

	protected override void OnStart()
	{
		if ( !_modelApplied && !string.IsNullOrEmpty( WeaponId ) )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				bool isIed = WeaponId == "weapon_traitor_ied";
				string mountPath = isIed
					? "mount://gmod/models/props_junk/cardboard_jox004a.mdl.vmdl"
					: ZGModContent.ResolveWeaponDropModelPath( WeaponId );
				Color fallbackTint = WeaponId == "weapon_claymore" ? new Color( 0.25f, 0.38f, 0.22f ) : new Color( 0.8f, 0.2f, 0.16f );
				ZBlastUtil.ApplyMountedModel( mr, mountPath, ZModels.Dynamite, fallbackTint, mountedScale: isIed ? 0.65f : 1.0f, fallbackScale: isIed ? 0.4f : 0.55f );
				_modelApplied = true;
			}
		}

		// Visible SLAM red laser beam (ent_hg_slam/cl_init.lua:13-28 — LineRenderer, ZERO DebugOverlay!)
		if ( !Application.IsDedicatedServer && WeaponId == "weapon_hg_slam" )
		{
			_slamLaser = GameObject.AddComponent<LineRenderer>();
			_slamLaser.UseVectorPoints = true;
			_slamLaser.Width = 0.16f;
			_slamLaser.Color = new Color( 1f, 55f / 255f, 52f / 255f, 0.38f );
			_slamLaser.Additive = true;
			_slamLaser.Lighting = false;
			_slamLaser.CastShadows = false;
			_slamLaser.Enabled = false;
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}

	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}
	protected override void OnUpdate()
	{
		// Client-side SLAM visible red laser beam once armed
		if ( !Application.IsDedicatedServer && _slamLaser.IsValid() )
		{
			if ( IsArmed && !_detonated )
			{
				var laserStart = WorldPosition + WorldRotation.Forward * 3f;
				var laserEnd = laserStart + WorldRotation.Forward * 700f;
				var tr = Scene.Trace.Ray( laserStart, laserEnd )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "effect", "trigger", "pickup", "projectile" )
					.Run();
				_slamLaser.VectorPoints = [laserStart, tr.Hit ? tr.HitPosition : laserEnd];
				_slamLaser.Enabled = true;
			}
			else
			{
				_slamLaser.Enabled = false;
			}
		}

		Server_OnUpdate();
	}
}

public sealed partial class ZRpgRocket : Component
{
	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "weapon_hg_rpg";
	public Vector3 Velocity { get; set; }
	public GameObject Attacker { get; set; }

	private const float SafetyArmDistance = 7f * 52.49f; // Exact 7m = 367.43 HU (rpg_projectile.lua:22)

	private Vector3 _startPos;
	private bool _safetyArmed;
	private float _bornAt;
	private float _nextTrail;
	private bool _detonated;
	private bool _modelApplied;
	private SoundHandle _motorLoop;
	private GameObject _trailEmitter;

	protected override void OnStart()
	{
		if ( !_modelApplied && !string.IsNullOrEmpty( WeaponId ) )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				string mountPath = WeaponId == "weapon_hg_rebelrpg"
					? "mount://gmod/models/weapons/tfa_hl2r/w_missile_launch.mdl.vmdl"
					: "mount://gmod/models/weapons/tfa_ins2/w_rpg7_projectile.mdl.vmdl";
				ZBlastUtil.ApplyMountedModel( mr, mountPath, ZModels.Missile, Color.White );
				_modelApplied = true;
			}
		}

		if ( !Application.IsDedicatedServer && !_trailEmitter.IsValid() )
			_trailEmitter = ZBloodSystem.CreateSmokeCloudEmitter( Scene, GameObject, -Vector3.Forward * 10f, 0.42f, new Color( 0.74f, 0.72f, 0.68f, 0.75f ), rate: 24f, liftZ: 12f, maxScale: 62f );
	}

	private void CleanupClientEffects( bool duringDestroy = false )
	{
		if ( _motorLoop.IsValid() )
		{
			_motorLoop.Stop( 0.12f );
			_motorLoop = null;
		}
		if ( _trailEmitter.IsValid() )
		{
			if ( !duringDestroy && !GameObject.IsDestroyed && !_trailEmitter.IsDestroyed && _trailEmitter.Scene.IsValid() )
				ZBloodSystem.StopSmokeCloudEmitter( _trailEmitter, 5.5f );
			_trailEmitter = null;
		}
	}

	protected override void OnDisabled() => CleanupClientEffects( duringDestroy: true );

	protected override void OnDestroy() => CleanupClientEffects( duringDestroy: true );

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || _detonated ) return;
		_motorLoop = ZBallisticsAudioHub.EnsureClientLoop( _motorLoop, "mount://gmod/sound/weapons/ins2rpg7/rpg_rocket_loop.wav.vsnd", ZSounds.SmokeHiss, WorldPosition, 0.72f, 1.0f, 3200f );
		if ( Time.Now >= _nextTrail )
		{
			_nextTrail = Time.Now + 0.05f;
			var nozzleDir = -WorldRotation.Forward;
			ZBloodSystem.SpawnFlameSplash( Scene, WorldPosition + nozzleDir * 11f, ZBallistics.SafeLookAt( nozzleDir ), 0.34f, lifetime: 0.16f, directional: true );
		}
	}

	protected override void OnFixedUpdate()
	{
		Server_OnFixedUpdate();
	}
}

public sealed partial class ZUnexplodedRocket : Component, Component.IDamageable
{
	public static readonly HashSet<ZUnexplodedRocket> All = new();
	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );
	protected override void OnDestroy() => All.Remove( this );

	private static readonly string[] DoubtPhrases =
	[
		"Should I really do this...",
		"What if I explode",
		"I hope this thing doesn't blow up",
		"Hopefully it won't explode",
		"God give me strength",
		"If it blows up, it blows up..."
	];

	private static readonly string[] ReliefPhrases =
	[
		"Thank God",
		"I thought I was going to die",
		"Lord I thought it was about to explode",
		"What a relief",
		"My God I thought I was going to die",
		"Hah, not as scary as I thought",
		"Now everything is safe"
	];

	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "weapon_hg_rpg";
	[Sync( SyncFlags.FromHost )] public bool IsLiveDud { get; set; }
	public GameObject Attacker { get; set; }

	private bool _detonated;
	private bool _warned;
	private bool _extracting;
	private ZPlayer _extractor;
	private int _extractStep;
	private float _nextExtractTick;
	private bool _modelApplied;

	protected override void OnStart()
	{
		if ( !_modelApplied )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				string mountPath = WeaponId == "weapon_hg_rebelrpg"
					? "mount://gmod/models/weapons/tfa_hl2r/w_missile_launch.mdl.vmdl"
					: "mount://gmod/models/weapons/tfa_ins2/w_rpg7_projectile.mdl.vmdl";
				ZBlastUtil.ApplyMountedModel( mr, mountPath, ZModels.Missile, Color.White );
				_modelApplied = true;
			}
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}

	protected override void OnUpdate()
	{
		Server_OnUpdate();
	}
}

public sealed partial class ZFireZone : Component
{
	private static readonly List<ZFireZone> _all = new();
	private static Scene _registryScene;
	private const int MaxFireZones = 28;

	public static IReadOnlyList<ZFireZone> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZFireZone> GetAllInScene( Scene scene )
	{
		EnsureRegistryScene( scene );
		for ( int i = _all.Count - 1; i >= 0; i-- )
		{
			var f = _all[i];
			if ( !f.IsValid() || !f.Active || f.Scene != scene )
				_all.RemoveAt( i );
		}
		return _all;
	}

	private static void EnsureRegistryScene( Scene scene )
	{
		if ( !scene.IsValid() )
		{
			_all.Clear();
			_registryScene = null;
			return;
		}
		if ( _registryScene == scene ) return;
		_all.Clear();
		_registryScene = scene;
		foreach ( var f in scene.GetAllComponents<ZFireZone>() )
		{
			if ( f.IsValid() && f.Active )
				_all.Add( f );
		}
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsValid() )
		{
			EnsureRegistryScene( Scene );
			if ( !_all.Contains( this ) )
				_all.Add( this );
		}
	}

	private static readonly string[] FireLoopSounds =
	[
		"mount://gmod/sound/ambient/fire/fire_small_loop2.wav.vsnd",
		"mount://gmod/sound/ambient/fire/fire_med_loop1.wav.vsnd",
		"mount://gmod/sound/ambient/fire/fire_big_loop1.wav.vsnd",
		"mount://gmod/sound/ambient/fire/firebig.wav.vsnd"
	];

	[Sync( SyncFlags.FromHost )] public float Duration { get; set; } = 18f;
	[Sync( SyncFlags.FromHost )] public float EndAt { get; set; }
	private float _bornAt;
	private float _life = 18f;
	private float _nextDmg;
	private float _clientBornAt;
	private float _nextSmokePlume;
	private bool _floorScorched;
	private bool _hasLight;
	private GameObject _fxChild;
	private SoundHandle _fireLoop;
	private string _chosenLoop;
	public GameObject Attacker { get; set; }

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;

		// Cap active non-shadow fire PointLights to at most 2 within 160u (Molotov cluster GTX 1660 budget; #428 #1)
		int nearbyLit = 0;
		var allFires = GetAllInScene( Scene );
		for ( int i = 0; i < allFires.Count; i++ )
		{
			var other = allFires[i];
			if ( other.IsValid() && other != this && other._hasLight && other.WorldPosition.DistanceSquared( WorldPosition ) <= 160f * 160f )
				nearbyLit++;
		}
		_hasLight = nearbyLit < 2;
		_fxChild = ZBloodSystem.SpawnFireZoneVfx( Scene, GameObject, Vector3.Zero, 1.25f, enableLight: _hasLight, firstPersonSafe: false );

		// Ignition woosh + random vFire crackle loop (vfire_cluster/shared.lua:214-268)
		_clientBornAt = Time.Now;
		_nextSmokePlume = Time.Now + Game.Random.Float( 0.6f, 1.8f );
		ZGModContent.TryPlayMountedSound( "mount://gmod/sound/ambient/fire/mtov_flame2.wav.vsnd", WorldPosition, 0.55f, Game.Random.Float( 0.92f, 1.08f ), 1400f );
		_chosenLoop = FireLoopSounds[Game.Random.Int( 0, FireLoopSounds.Length - 1 )];
		_fireLoop = ZBallisticsAudioHub.EnsureClientLoop( _fireLoop, _chosenLoop, ZSounds.FireLoop, WorldPosition, 0.45f, 0.85f, 1400f );
	}

	private void CleanupClientEffects( bool duringDestroy = false )
	{
		_hasLight = false;
		if ( _fxChild.IsValid() )
		{
			if ( !duringDestroy && !GameObject.IsDestroyed && !_fxChild.IsDestroyed && _fxChild.Scene.IsValid() )
				ZBloodSystem.StopSmokeCloudEmitter( _fxChild, 1.5f );
			_fxChild = null;
		}
		if ( _fireLoop.IsValid() )
		{
			_fireLoop.Stop( 0.25f );
			_fireLoop = null;
		}
	}

	protected override void OnDisabled()
	{
		_all.Remove( this );
		CleanupClientEffects( duringDestroy: true );
	}

	protected override void OnDestroy()
	{
		_all.Remove( this );
		CleanupClientEffects( duringDestroy: true );
	}

	protected override void OnUpdate()
	{
		// Client fire crackle modulation + delayed floor scorch + dark smoke plume (vfire_smoke_plume.lua, fire_creation.lua:206-220)
		if ( !Application.IsDedicatedServer && Duration > 0.1f )
		{
			if ( EndAt > 0f && Time.Now >= EndAt - 0.08f )
			{
				CleanupClientEffects();
			}
			else
			{
				float rem = EndAt > 0f ? MathF.Max( EndAt - Time.Now, 0f ) : Duration;
				float lifeFrac = Math.Clamp( rem / Duration, 0f, 1f );
				float vol = Math.Clamp( 0.14f + 0.38f * lifeFrac, 0.08f, 0.55f );
				float pitch = 1.2f - 0.4f * lifeFrac;
				_fireLoop = ZBallisticsAudioHub.EnsureClientLoop( _fireLoop, _chosenLoop, ZSounds.FireLoop, WorldPosition, vol, pitch, 1400f );

				if ( !_floorScorched && Time.Now - _clientBornAt >= 1.5f )
				{
					_floorScorched = true;
					ZBloodSystem.SpawnScorchDecal( Scene, WorldPosition, Vector3.Up, Game.Random.Float( 68f, 110f ), 65f, null );
				}
				if ( Time.Now >= _nextSmokePlume )
				{
					_nextSmokePlume = Time.Now + Game.Random.Float( 2.0f, 3.0f );
					ZBallisticsAudioHub.SpawnLowBillowSmokeFx( Scene, WorldPosition + Vector3.Up * 12f, 1.2f, new Color( 0.14f, 0.14f, 0.15f, 0.48f ), liftZ: 95f );
				}
			}
		}

		Server_OnUpdate();
	}
}

public sealed partial class ZSmokeCloud : Component
{
	public static readonly HashSet<ZSmokeCloud> All = new();
	private const int MaxSmokeClouds = 12;

	protected override void OnEnabled() => All.Add( this );

	[Sync( SyncFlags.FromHost )] public float EndAt { get; set; }
	private float _bornAt;
	private GameObject _smokeEmitter;
	private SoundHandle _hissLoop;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		_smokeEmitter = ZBloodSystem.CreateSmokeCloudEmitter( Scene, GameObject, Vector3.Up * 6f, 1.05f, new Color( 0.84f, 0.84f, 0.86f, 0.95f ), rate: 11.5f, liftZ: 7f, maxScale: 245f, denseBillow: true );
	}

	private void CleanupClientEffects( bool duringDestroy = false )
	{
		if ( _smokeEmitter.IsValid() )
		{
			if ( !duringDestroy && !GameObject.IsDestroyed && !_smokeEmitter.IsDestroyed && _smokeEmitter.Scene.IsValid() )
				ZBloodSystem.StopSmokeCloudEmitter( _smokeEmitter, 15f );
			_smokeEmitter = null;
		}
		if ( _hissLoop.IsValid() )
		{
			_hissLoop.Stop( 0.25f );
			_hissLoop = null;
		}
	}

	protected override void OnDisabled()
	{
		All.Remove( this );
		CleanupClientEffects( duringDestroy: true );
	}

	protected override void OnDestroy()
	{
		All.Remove( this );
		CleanupClientEffects( duringDestroy: true );
	}

	protected override void OnUpdate()
	{
		Server_OnUpdate();
	}
}

public sealed partial class ZCyanideCloud : Component
{
	[Sync( SyncFlags.FromHost )] public bool IsReleasing { get; set; }
	private SoundHandle _hissLoop;
	private float _nextVapor;
	private bool _modelApplied;
	protected override void OnStart()
	{
		if ( !_modelApplied )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				ZBlastUtil.ApplyMountedModel( mr, "mount://gmod/models/jordfood/jtun.mdl.vmdl", ZModels.ColaCan, new Color( 0.22f, 0.34f, 0.26f ) );
				_modelApplied = true;
			}
		}
	}

	private void StopHissLoop()
	{
		if ( _hissLoop.IsValid() )
		{
			_hissLoop.Stop( 0.25f );
			_hissLoop = null;
		}
	}

	protected override void OnDisabled() => StopHissLoop();

	protected override void OnDestroy() => StopHissLoop();

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer && IsReleasing )
		{
			_hissLoop = ZBallisticsAudioHub.EnsureClientLoop( _hissLoop, "mount://gmod/sound/ambient/water/leak_1.wav.vsnd", ZSounds.SmokeHiss, WorldPosition, 0.12f, 1.35f, 260f );
			if ( Time.Now >= _nextVapor )
			{
				_nextVapor = Time.Now + 3.0f;
				ZBallisticsAudioHub.SpawnLowBillowSmokeFx( Scene, WorldPosition + Vector3.Up * 3f, 0.20f, new Color( 0.65f, 0.72f, 0.65f, 0.08f ), liftZ: -12f );
			}
		}

		Server_OnUpdate();
	}
}

public sealed partial class ZBombEntity : Component
{
	private const float BombFuseDuration = 90f;

	[Sync( SyncFlags.FromHost )] public bool IsPlanted { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsDefused { get; set; }
	[Sync( SyncFlags.FromHost )] public float ExplodeAt { get; set; }
	[Sync( SyncFlags.FromHost )] public string KnownMask { get; set; } = "******";
	[Sync( SyncFlags.FromHost )] public bool LedOn { get; set; }

	private float _elapsedBeforeDisarm;
	private bool _exploded;
	private bool _modelApplied;
	private ModelRenderer _ledMr;

	public float TimeRemaining => IsPlanted ? MathF.Max( 0f, ExplodeAt - Time.Now ) : MathF.Max( 0f, BombFuseDuration - _elapsedBeforeDisarm );

	[Rpc.Host]
	public void SubmitCodeRpc( string code )
	{
		Server_SubmitCode( code );
	}
	protected override void OnStart()
	{
		if ( !_modelApplied )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				ZBlastUtil.ApplyMountedModel( mr, "mount://gmod/models/jmod/explosives/bombs/c4/w_c4_planted.mdl.vmdl", ZModels.Dynamite, new Color( 0.85f, 0.15f, 0.12f ) );
				_modelApplied = true;
			}
		}

		// Tiny blinking red armed LED visual (NO PointLight, NO DebugOverlay!)
		if ( !Application.IsDedicatedServer )
		{
			var ledGo = new GameObject( true, "BombLed" );
			ledGo.Parent = GameObject;
			ledGo.LocalPosition = new Vector3( 0f, 0f, 5.2f );
			ledGo.LocalScale = 0.032f;
			ledGo.NetworkMode = NetworkMode.Never;
			ledGo.Tags.Add( "effect" );
			_ledMr = ledGo.AddComponent<ModelRenderer>();
			_ledMr.Model = Model.Sphere;
			_ledMr.RenderType = ModelRenderer.ShadowRenderType.Off;
			_ledMr.Tint = new Color( 1f, 0.08f, 0.05f, 1f );
			_ledMr.Enabled = false;
		}
	}

	protected override void OnUpdate()
	{
		if ( _ledMr.IsValid() )
			_ledMr.Enabled = IsPlanted && LedOn && !_exploded;

		Server_OnUpdate();
	}
}

public sealed partial class ZThrownSpoon : Component
{
	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "";
	private float _expireAt;
	private bool _modelApplied;
	private GameObject _visualGo;
	private SkinnedModelRenderer _visualMr;
	private string _appliedWeaponId = "";
	private int _appliedMountGen = -1;

	private static string ResolveSpoonModelPath( string weaponId )
		=> !string.IsNullOrEmpty( weaponId ) && (weaponId.Contains( "rgd", StringComparison.OrdinalIgnoreCase ) || weaponId.Contains( "f1", StringComparison.OrdinalIgnoreCase ))
			? "mount://gmod/models/weapons/arc9/darsu_eft/skobas/rgd5_skoba.mdl.vmdl"
			: "mount://gmod/models/weapons/arc9/darsu_eft/skobas/m67_skoba.mdl.vmdl";

	private void EnsureVisualApplied()
	{
		if ( Application.IsDedicatedServer ) return;
		int gen = ZGModContent.IndexGeneration;
		string wid = WeaponId ?? "";
		bool weaponChanged = !_modelApplied || !string.Equals( _appliedWeaponId, wid, StringComparison.OrdinalIgnoreCase );
		bool mountRefreshed = gen > 0 && _appliedMountGen != gen;
		bool missingVisual = !_visualMr.IsValid();
		if ( !weaponChanged && !mountRefreshed && !missingVisual ) return;

		_appliedWeaponId = wid;
		if ( gen > 0 ) _appliedMountGen = gen;
		ZBlastUtil.ApplyCenteredVisualChild(
			this, ref _visualGo, ref _visualMr,
			ResolveSpoonModelPath( wid ),
			ZModels.Box,
			new Color( 0.35f, 0.38f, 0.32f ),
			mountedScale: 1.0f,
			fallbackScale: 0.08f );
		_modelApplied = true;
	}

	protected override void OnStart() => EnsureVisualApplied();

	protected override void OnDestroy()
	{
		if ( _visualGo.IsValid() ) _visualGo.Destroy();
		_visualGo = null;
		_visualMr = null;
	}

	protected override void OnUpdate()
	{
		EnsureVisualApplied();
		Server_OnUpdate();
	}
}

public sealed partial class ZMatchEntity : Component
{
	private static readonly HashSet<ZMatchEntity> ActiveMatches = new();
	private const int MaxNearbyMatchLights = 2;

	[Sync( SyncFlags.FromHost )] public bool IsLit { get; set; } = true;
	public GameObject Attacker { get; set; }

	private GameObject _visualGo;
	private ModelRenderer _visualMr;
	private GameObject _flameGo;
	private PointLight _flameLight;
	private bool _hasLight;
	private bool _wasLitClient;
	private float _spawnedAt;
	private float _litUntil;
	private float _despawnAt;
	private float _nextIgniteTick;
	private float _settledSince = -1f;

	protected override void OnEnabled() => ActiveMatches.Add( this );
	protected override void OnDisabled()
	{
		ActiveMatches.Remove( this );
		CleanupFlame();
	}

	protected override void OnDestroy()
	{
		ActiveMatches.Remove( this );
		CleanupFlame();
	}

	private void CleanupFlame()
	{
		_hasLight = false;
		_flameLight = null;
		if ( _flameGo.IsValid() )
		{
			if ( !GameObject.IsDestroyed && !_flameGo.IsDestroyed && _flameGo.Scene.IsValid() )
				ZBloodSystem.StopSmokeCloudEmitter( _flameGo, 0.4f );
			else
				_flameGo.Destroy();
			_flameGo = null;
		}
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;

		_visualGo = new GameObject( true, "MatchVisual" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
		_visualGo.Tags.Add( "effect" );
		_visualMr = _visualGo.AddComponent<ModelRenderer>();
		_visualMr.RenderType = ModelRenderer.ShadowRenderType.Off;

		const float matchScale = 0.45f;
		var alignRot = Rotation.FromPitch( 90f );
		void ApplyMatchMesh( Model m )
		{
			if ( !_visualGo.IsValid() || !_visualMr.IsValid() || m is null ) return;
			_visualMr.Model = m;
			_visualGo.LocalScale = matchScale;
			_visualGo.LocalRotation = alignRot;
			_visualGo.LocalPosition = -(alignRot * (m.Bounds.Center * matchScale));
			ZGModContent.FixMissingMaterials( _visualMr, false, isWeapon: false );
		}

		string mp = ZGModContent.ResolvePath( "mount://gmod/models/weapons/gleb/matchhead.mdl.vmdl" );
		bool asyncDone = false;
		var mdl = ZGModContent.GetModelOrFallback( mp, ZModels.Box, loaded =>
		{
			asyncDone = true;
			ApplyMatchMesh( loaded );
		}, out bool ok );
		if ( !asyncDone && mdl is not null )
		{
			if ( ok ) ApplyMatchMesh( mdl );
			else
			{
				_visualMr.Model = mdl;
				_visualGo.LocalScale = 0.04f;
				_visualMr.Tint = new Color( 0.72f, 0.56f, 0.36f );
			}
		}

		_wasLitClient = IsLit;
		if ( IsLit && Scene.IsValid() )
		{
			int nearbyLit = 0;
			foreach ( var other in ActiveMatches )
			{
				if ( other.IsValid() && other != this && other.Scene == Scene && other._hasLight
					&& other.WorldPosition.DistanceSquared( WorldPosition ) <= 200f * 200f )
					nearbyLit++;
			}
			_hasLight = nearbyLit < MaxNearbyMatchLights;
			_flameGo = ZBloodSystem.SpawnMatchFlameVfx( Scene, GameObject, new Vector3( 2.35f, 0f, 0.25f ), enableLight: _hasLight, lightRadius: 95f );
			_flameLight = _flameGo?.GetComponentInChildren<PointLight>();
		}
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer )
		{
			if ( IsLit && _flameLight.IsValid() )
			{
				float flick = 1.3f + 0.22f * MathF.Sin( Time.Now * 27f + GameObject.Id.GetHashCode() );
				_flameLight.LightColor = new Color( 1.0f, 0.58f, 0.18f ) * flick;
				_flameLight.Shadows = false;
			}
			if ( _wasLitClient && !IsLit )
			{
				_wasLitClient = false;
				CleanupFlame();
				if ( Scene.IsValid() )
					ZBallisticsAudioHub.SpawnLowBillowSmokeFx( Scene, WorldPosition + Vector3.Up * 1.5f, 0.16f, new Color( 0.65f, 0.65f, 0.68f, 0.35f ), liftZ: 18f );
			}
		}

		Server_OnUpdate();
	}
}

public sealed partial class ZDoorWedge : Component, Component.IDamageable
{
	public static readonly HashSet<ZDoorWedge> All = new();
	private readonly List<ZDoor> _jammedDoors = new();
	private bool _modelApplied;

	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );

	protected override void OnStart()
	{
		if ( !_modelApplied )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				ZBlastUtil.ApplyMountedModel( mr, "mount://gmod/models/props_junk/wood_pallet001a_chunka1.mdl.vmdl", ZModels.WoodenCrate, new Color( 0.58f, 0.42f, 0.24f ), mountedScale: 1.0f, fallbackScale: 0.22f );
				_modelApplied = true;
			}
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}

	protected override void OnDestroy()
	{
		All.Remove( this );
		if ( Networking.IsHost )
			UnjamDoors();
	}
}

public sealed partial class ZMotionDetector : Component, Component.IDamageable
{
	public static readonly HashSet<ZMotionDetector> All = new();
	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );
	protected override void OnDestroy() => All.Remove( this );

	[Sync( SyncFlags.FromHost )] public bool IsArmed { get; set; }
	public GameObject OwnerObj { get; set; }

	private float _armAt;
	private float _nextAlarm;
	private bool _modelApplied;
	private LineRenderer _beam;

	protected override void OnStart()
	{
		if ( !_modelApplied )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				ZBlastUtil.ApplyMountedModel( mr, ZGModContent.ResolveWeaponDropModelPath( "weapon_hg_motiontracker" ), ZModels.Dynamite, new Color( 0.16f, 0.65f, 0.25f ), mountedScale: 1.0f, fallbackScale: 0.45f );
				_modelApplied = true;
			}
		}

		if ( !Application.IsDedicatedServer )
		{
			_beam = GameObject.AddComponent<LineRenderer>();
			_beam.UseVectorPoints = true;
			_beam.Width = 0.25f;
			_beam.Color = new Color( 0.15f, 0.95f, 0.32f, 0.3f );
			_beam.Additive = true;
			_beam.Lighting = false;
			_beam.CastShadows = false;
			_beam.Enabled = false;
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}
	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer && _beam.IsValid() )
		{
			if ( IsArmed )
			{
				var s = WorldPosition + WorldRotation.Forward * 3f;
				var e = s + WorldRotation.Forward * 700f;
				var tr = Scene.Trace.Ray( s, e ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "effect", "trigger", "pickup", "projectile" ).Run();
				_beam.VectorPoints = [s, tr.Hit ? tr.HitPosition : e];
				_beam.Enabled = true;
			}
			else
			{
				_beam.Enabled = false;
			}
		}

		Server_OnUpdate();
	}
}

public sealed partial class ZBugbaitEntity : Component, Component.ICollisionListener
{
	private float _spawnedAt;
	private bool _shattered;
	private bool _modelApplied;
	private GameObject _visualGo;
	private SkinnedModelRenderer _visualMr;
	private int _appliedMountGen = -1;

	private void EnsureVisualApplied()
	{
		if ( Application.IsDedicatedServer ) return;
		int gen = ZGModContent.IndexGeneration;
		bool mountRefreshed = gen > 0 && _appliedMountGen != gen;
		bool missingVisual = !_visualMr.IsValid();
		if ( _modelApplied && !mountRefreshed && !missingVisual ) return;

		if ( gen > 0 ) _appliedMountGen = gen;
		ZBlastUtil.ApplyCenteredVisualChild(
			this, ref _visualGo, ref _visualMr,
			"mount://gmod/models/mmod/weapons/w_bugbait.mdl.vmdl",
			ZModels.W_Grenade,
			new Color( 0.42f, 0.65f, 0.2f ),
			weaponId: "weapon_hg_bugbait",
			mountedScale: 1.0f,
			fallbackScale: 0.65f );
		_modelApplied = true;
	}

	protected override void OnStart() => EnsureVisualApplied();

	protected override void OnDestroy()
	{
		if ( _visualGo.IsValid() ) _visualGo.Destroy();
		_visualGo = null;
		_visualMr = null;
	}

	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}

	protected override void OnUpdate()
	{
		EnsureVisualApplied();
		Server_OnUpdate();
	}
}

internal static class ZLodgingUtil
{
	public static readonly string[] CanonicalBones =
	[
		"ValveBiped.Bip01_Head1",
		"ValveBiped.Bip01_Neck1",
		"ValveBiped.Bip01_Spine2",
		"ValveBiped.Bip01_Spine1",
		"ValveBiped.Bip01_Pelvis",
		"ValveBiped.Bip01_L_UpperArm",
		"ValveBiped.Bip01_L_Forearm",
		"ValveBiped.Bip01_L_Hand",
		"ValveBiped.Bip01_R_UpperArm",
		"ValveBiped.Bip01_R_Forearm",
		"ValveBiped.Bip01_R_Hand",
		"ValveBiped.Bip01_L_Thigh",
		"ValveBiped.Bip01_L_Calf",
		"ValveBiped.Bip01_R_Thigh",
		"ValveBiped.Bip01_R_Calf",
		"ValveBiped.Bip01_L_Foot"
	];

	public static bool IsFinite( Vector3 v ) => float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );
	public static bool IsFinite( Rotation r ) => float.IsFinite( r.x ) && float.IsFinite( r.y ) && float.IsFinite( r.z ) && float.IsFinite( r.w );

	public static Transform GetAnalyticalPlayerBoneTransform( ZPlayer ply, string boneName )
	{
		if ( ply.Fake?.IsFaked == true )
		{
			var pelvis = ply.Fake.GetPelvisPosition();
			return new Transform( IsFinite( pelvis ) ? pelvis : ply.WorldPosition, ply.WorldRotation, 1f );
		}
		float crouchScale = ply.IsCrouching ? 0.68f : 1f;
		float h = 44f;
		float side = 0f;
		if ( !string.IsNullOrEmpty( boneName ) )
		{
			if ( boneName.Contains( "Head", StringComparison.OrdinalIgnoreCase ) ) h = 64f;
			else if ( boneName.Contains( "Neck", StringComparison.OrdinalIgnoreCase ) ) h = 57f;
			else if ( boneName.Contains( "Spine2", StringComparison.OrdinalIgnoreCase ) ) h = 47f;
			else if ( boneName.Contains( "Spine1", StringComparison.OrdinalIgnoreCase ) ) h = 40f;
			else if ( boneName.Contains( "Pelvis", StringComparison.OrdinalIgnoreCase ) ) h = 34f;
			else if ( boneName.Contains( "UpperArm", StringComparison.OrdinalIgnoreCase ) ) { h = 50f; side = 9f; }
			else if ( boneName.Contains( "Forearm", StringComparison.OrdinalIgnoreCase ) ) { h = 41f; side = 11f; }
			else if ( boneName.Contains( "Hand", StringComparison.OrdinalIgnoreCase ) ) { h = 33f; side = 12f; }
			else if ( boneName.Contains( "Thigh", StringComparison.OrdinalIgnoreCase ) ) { h = 26f; side = 5f; }
			else if ( boneName.Contains( "Calf", StringComparison.OrdinalIgnoreCase ) ) { h = 14f; side = 5f; }
			else if ( boneName.Contains( "Foot", StringComparison.OrdinalIgnoreCase ) ) { h = 4f; side = 5f; }
		}
		if ( !string.IsNullOrEmpty( boneName ) && boneName.Contains( "_L_", StringComparison.OrdinalIgnoreCase ) ) side = -side;
		var rot = ply.WorldRotation;
		var pos = ply.WorldPosition + Vector3.Up * (h * crouchScale) + rot.Right * side;
		return new Transform( pos, rot, 1f );
	}

	public static bool TryResolveTargetBaseTransform( GameObject targetGo, string boneName, out Transform baseTx )
	{
		baseTx = global::Transform.Zero;
		if ( !targetGo.IsValid() || targetGo.IsDestroyed ) return false;

		var ply = targetGo.GetComponent<ZPlayer>() ?? targetGo.GetComponentInParent<ZPlayer>();
		if ( ply.IsValid() )
		{
			if ( !string.IsNullOrEmpty( boneName ) && ply.TryGetBoneWorld( boneName, out var bTx, out _ ) && IsFinite( bTx.Position ) && IsFinite( bTx.Rotation ) )
			{
				baseTx = bTx.WithScale( 1f );
				return true;
			}
			if ( ply.TryGetBoneWorld( "ValveBiped.Bip01_Spine2", out var sTx, out _ ) && IsFinite( sTx.Position ) && IsFinite( sTx.Rotation ) )
			{
				baseTx = sTx.WithScale( 1f );
				return true;
			}
			if ( ply.TryGetBoneWorld( "ValveBiped.Bip01_Pelvis", out var pTx, out _ ) && IsFinite( pTx.Position ) && IsFinite( pTx.Rotation ) )
			{
				baseTx = pTx.WithScale( 1f );
				return true;
			}
			baseTx = GetAnalyticalPlayerBoneTransform( ply, boneName );
			return IsFinite( baseTx.Position ) && IsFinite( baseTx.Rotation );
		}

		var corpse = targetGo.GetComponent<ZCorpse>() ?? targetGo.GetComponentInParent<ZCorpse>();
		if ( corpse.IsValid() )
		{
			if ( !string.IsNullOrEmpty( boneName ) && corpse.TryGetLiveBoneWorld( boneName, out var cTx ) && IsFinite( cTx.Position ) && IsFinite( cTx.Rotation ) )
			{
				baseTx = cTx.WithScale( 1f );
				return true;
			}
			if ( corpse.TryGetLiveBoneWorld( "ValveBiped.Bip01_Pelvis", out var cpTx ) && IsFinite( cpTx.Position ) && IsFinite( cpTx.Rotation ) )
			{
				baseTx = cpTx.WithScale( 1f );
				return true;
			}
			if ( corpse.TryGetLiveBoneWorld( "pelvis", out var cp2Tx ) && IsFinite( cp2Tx.Position ) && IsFinite( cp2Tx.Rotation ) )
			{
				baseTx = cp2Tx.WithScale( 1f );
				return true;
			}
			baseTx = new Transform( corpse.GetCenter(), corpse.WorldRotation, 1f );
			return IsFinite( baseTx.Position ) && IsFinite( baseTx.Rotation );
		}

		baseTx = targetGo.WorldTransform.WithScale( 1f );
		return IsFinite( baseTx.Position ) && IsFinite( baseTx.Rotation );
	}

	public static bool ApplyLodgedPose(
		GameObject selfGo,
		bool isLodged,
		Guid targetId,
		string boneName,
		Vector3 localPos,
		Rotation localRot,
		ref GameObject cachedGo,
		ref Guid cachedGuid )
	{
		if ( !isLodged || !selfGo.IsValid() || selfGo.IsDestroyed ) return false;

		var rb = selfGo.GetComponent<Rigidbody>();
		if ( rb.IsValid() && rb.MotionEnabled )
		{
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
			rb.MotionEnabled = false;
		}

		Vector3 worldPos;
		Rotation worldRot;
		if ( targetId == Guid.Empty )
		{
			worldPos = localPos;
			worldRot = localRot;
		}
		else
		{
			if ( cachedGuid != targetId || !cachedGo.IsValid() || cachedGo.IsDestroyed )
			{
				cachedGuid = targetId;
				cachedGo = selfGo.Scene?.Directory?.FindByGuid( targetId );
			}
			if ( !TryResolveTargetBaseTransform( cachedGo, boneName, out var baseTx ) )
				return false;
			worldPos = baseTx.PointToWorld( localPos );
			worldRot = baseTx.Rotation * localRot;
		}

		if ( !IsFinite( worldPos ) || !IsFinite( worldRot ) ) return false;
		selfGo.WorldPosition = worldPos;
		selfGo.WorldRotation = worldRot;

		if ( !Application.IsDedicatedServer )
		{
			var mr = selfGo.GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				var cam = selfGo.Scene?.Camera;
				bool tooCloseToFace = targetId != Guid.Empty && cam.IsValid() && cam.WorldPosition.Distance( worldPos ) < 14f;
				mr.RenderType = tooCloseToFace ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
			}
		}
		return true;
	}
}

public sealed partial class ZThrowableWeapon : Component, Component.ICollisionListener
{
	public static readonly HashSet<ZThrowableWeapon> All = new();

	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "weapon_hg_shuriken";
	[Sync( SyncFlags.FromHost )] public bool IsLodged { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid LodgedTargetId { get; set; }
	[Sync( SyncFlags.FromHost )] public string LodgedBoneName { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public Vector3 LodgedLocalPos { get; set; }
	[Sync( SyncFlags.FromHost )] public Rotation LodgedLocalRot { get; set; } = Rotation.Identity;
	public bool CurarePoisoned { get; set; }
	public float BaseDamage { get; set; } = 15f;
	public GameObject Attacker { get; set; }

	private float _spawnedAt;
	private bool _modelApplied;
	private GameObject _cachedTargetGo;
	private Guid _cachedTargetGuid;

	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );
	protected override void OnDestroy() => All.Remove( this );

	protected override void OnStart()
	{
		if ( !_modelApplied && !string.IsNullOrEmpty( WeaponId ) )
		{
			var mr = GetComponent<ModelRenderer>();
			var def = ZWeaponDatabase.Get( WeaponId );
			if ( mr.IsValid() )
			{
				ZBlastUtil.ApplyMountedModel( mr, ZGModContent.ResolveWeaponDropModelPath( WeaponId ), def?.WorldModel ?? ZModels.W_Crowbar, Color.White );
				_modelApplied = true;
			}
		}
	}

	internal bool UpdateLodgedTransform()
	{
		return ZLodgingUtil.ApplyLodgedPose( GameObject, IsLodged, LodgedTargetId, LodgedBoneName, LodgedLocalPos, LodgedLocalRot, ref _cachedTargetGo, ref _cachedTargetGuid );
	}

	public static void UpdateAllLodgedFor( Guid targetId )
	{
		if ( targetId == Guid.Empty ) return;
		foreach ( var w in All )
		{
			if ( w.IsValid() && w.IsLodged && w.LodgedTargetId == targetId )
				w.UpdateLodgedTransform();
		}
	}

	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}

	protected override void OnUpdate()
	{
		if ( IsLodged )
			UpdateLodgedTransform();
		Server_OnUpdate();
	}
}

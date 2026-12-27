using Sandbox.Audio;

namespace ZCity;

public sealed partial class ZOrganism : Component
{
	public const float FakeSpine1 = 1.0f;
	public const float FakeSpine2 = 1.0f;
	public const float FakeSpine3 = 0.5f;
	public const float BrainDeathScale = 4.0f;
	public const float BrainDeathThreshold = 0.7f * BrainDeathScale; // 2.8f (4x original 0.7f)
	public const float BrainMax = 1.0f * BrainDeathScale;            // 4.0f (4x original 1.0f)
	public const float TickInterval = 0.1f;
	[Sync( SyncFlags.FromHost )] public bool Alive { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool Otrub { get; set; }
	[Sync( SyncFlags.FromHost )] public bool NeedFakeFlag { get; set; }
	[Sync( SyncFlags.FromHost )] public bool CanMove { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool CanMoveHead { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool Incapacitated { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Critical { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 100f;
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; set; } = 100f;
	[Sync( SyncFlags.FromHost )] public float Blood { get; set; } = 5000f;
	[Sync( SyncFlags.FromHost )] public float BleedRate { get; set; }
	[Sync( SyncFlags.FromHost )] public float InternalBleed { get; set; }
	[Sync( SyncFlags.FromHost )] public float InternalBleedHeal { get; set; }
	[Sync( SyncFlags.FromHost )] public ZBloodType BloodType { get; set; } = ZBloodType.ONeg;
	[Sync( SyncFlags.FromHost )] public float HemotransfusionShock { get; set; }
	[Sync( SyncFlags.FromHost )] public int WoundCount { get; set; }
	[Sync( SyncFlags.FromHost )] public int ArterialCount { get; set; }
	[Sync( SyncFlags.FromHost )] public bool ArteriaNeck { get; set; }
	[Sync( SyncFlags.FromHost )] public bool RArmArtery { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LArmArtery { get; set; }
	[Sync( SyncFlags.FromHost )] public bool RLegArtery { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LLegArtery { get; set; }
	[Sync( SyncFlags.FromHost )] public bool VomitInThroat { get; set; }
	[Sync( SyncFlags.FromHost )] public bool MaskVomited { get; set; }
	[Sync( SyncFlags.FromHost )] public float LungLDamage { get; set; }
	[Sync( SyncFlags.FromHost )] public float LungRDamage { get; set; }
	[Sync( SyncFlags.FromHost )] public float LungLPuncture { get; set; }
	[Sync( SyncFlags.FromHost )] public float LungRPuncture { get; set; }
	[Sync( SyncFlags.FromHost )] public float Trachea { get; set; }
	[Sync( SyncFlags.FromHost )] public float Pneumothorax { get; set; }
	[Sync( SyncFlags.FromHost )] public float Needle { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LungsFunction { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public float O2 { get; set; } = 30f;
	[Sync( SyncFlags.FromHost )] public float O2Range { get; set; } = 30f;
	[Sync( SyncFlags.FromHost )] public float O2Regen { get; set; } = 4f;
	[Sync( SyncFlags.FromHost )] public float O2CurRegen { get; set; } = 4f;
	[Sync( SyncFlags.FromHost )] public float CO { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HoldingBreath { get; set; }
	[Sync( SyncFlags.FromHost )] public float Mannitol { get; set; }
	[Sync( SyncFlags.FromHost )] public float Thiamine { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsSprayedAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float Heart { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HeartStop { get; set; }
	[Sync( SyncFlags.FromHost )] public float Pulse { get; set; } = 70f;
	[Sync( SyncFlags.FromHost )] public float Heartbeat { get; set; } = 70f;
	[Sync( SyncFlags.FromHost )] public float Brain { get; set; }
	/// <summary>Normalized brain damage ratio [0..1] relative to BrainMax (0.70 = lethal).</summary>
	public float BrainNorm => Math.Clamp( Brain / BrainMax, 0f, 1f );
	[Sync( SyncFlags.FromHost )] public float Consciousness { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float Disorientation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Posturing { get; set; }
	[Sync( SyncFlags.FromHost )] public float Skull { get; set; }
	[Sync( SyncFlags.FromHost )] public bool BandagedSkull { get; set; }
	[Sync( SyncFlags.FromHost )] public float Jaw { get; set; }
	[Sync( SyncFlags.FromHost )] public float Spine1 { get; set; }
	[Sync( SyncFlags.FromHost )] public float Spine2 { get; set; }
	[Sync( SyncFlags.FromHost )] public float Spine3 { get; set; }
	[Sync( SyncFlags.FromHost )] public bool NeckBroken { get; set; }
	[Sync( SyncFlags.FromHost )] public float Chest { get; set; }
	[Sync( SyncFlags.FromHost )] public float Pelvis { get; set; }
	[Sync( SyncFlags.FromHost )] public float Stomach { get; set; }
	[Sync( SyncFlags.FromHost )] public float Intestines { get; set; }
	[Sync( SyncFlags.FromHost )] public float Liver { get; set; }
	[Sync( SyncFlags.FromHost )] public float LLeg { get; set; }
	[Sync( SyncFlags.FromHost )] public float RLeg { get; set; }
	[Sync( SyncFlags.FromHost )] public float LArm { get; set; }
	[Sync( SyncFlags.FromHost )] public float RArm { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LLegDislocation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool RLegDislocation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LArmDislocation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool RArmDislocation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool JawDislocation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LLegAmputated { get; set; }
	[Sync( SyncFlags.FromHost )] public bool RLegAmputated { get; set; }
	[Sync( SyncFlags.FromHost )] public bool LArmAmputated { get; set; }
	[Sync( SyncFlags.FromHost )] public bool RArmAmputated { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HeadAmputated { get; set; }
	[Sync( SyncFlags.FromHost )] public float Shock { get; set; }
	[Sync( SyncFlags.FromHost )] public float Pain { get; set; }
	[Sync( SyncFlags.FromHost )] public float AvgPain { get; set; }
	[Sync( SyncFlags.FromHost )] public float PainAdd { get; set; }
	[Sync( SyncFlags.FromHost )] public float Analgesia { get; set; }
	[Sync( SyncFlags.FromHost )] public float AnalgesiaAdd { get; set; }
	[Sync( SyncFlags.FromHost )] public float Naloxone { get; set; }
	[Sync( SyncFlags.FromHost )] public float NaloxoneAdd { get; set; }
	[Sync( SyncFlags.FromHost )] public float Immobilization { get; set; }
	[Sync( SyncFlags.FromHost )] public float Tranquilizer { get; set; }
	[Sync( SyncFlags.FromHost )] public float StunUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float LightStunUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float TaseredUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float FencingUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float Adrenaline { get; set; }
	[Sync( SyncFlags.FromHost )] public float AdrenalineAdd { get; set; }
	[Sync( SyncFlags.FromHost )] public float Stamina { get; set; } = 180f;
	[Sync( SyncFlags.FromHost )] public float StaminaRange { get; set; } = 180f;
	[Sync( SyncFlags.FromHost )] public float StaminaMax { get; set; } = 180f;
	[Sync( SyncFlags.FromHost )] public float StaminaRegen { get; set; } = 1f;
	[ConVar( "hg_organism_stamina_sprint_mul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float StaminaSprintMul { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float Satiety { get; set; }
	[Sync( SyncFlags.FromHost )] public float Hungry { get; set; }
	[Sync( SyncFlags.FromHost )] public float Temperature { get; set; } = 36.7f;
	[Sync( SyncFlags.FromHost )] public float Fear { get; set; }
	[Sync( SyncFlags.FromHost )] public float Berserk { get; set; }
	[Sync( SyncFlags.FromHost )] public bool BerserkActive { get; set; }
	[Sync( SyncFlags.FromHost )] public float Noradrenaline { get; set; }
	[Sync( SyncFlags.FromHost )] public bool NoradrenalineActive { get; set; }
	[Sync( SyncFlags.FromHost )] public float Assimilated { get; set; }
	[Sync( SyncFlags.FromHost )] public bool FurryInfected { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Handcuffed { get; set; }
	[Sync( SyncFlags.FromHost )] public float VomitingUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float ChemistResistance { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float RecoilMul { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public bool Superfighter { get; set; }
	[Sync( SyncFlags.FromHost )] public bool CantCheckPulse { get; set; }
	[Sync( SyncFlags.FromHost )] public bool NoFreeze { get; set; }
	[Sync( SyncFlags.FromHost )] public bool GodMode { get; set; }
	[Sync( SyncFlags.FromHost )] public float TinnitusUntil { get; set; }
	public float LastHitTime = -100f;
	public bool IsDoctor;
	public float LocalTinnitusUntil { get; set; }
	public void TriggerLocalTinnitus( float seconds )
	{
		if ( !float.IsFinite( seconds ) || seconds <= 0f ) return;
		LocalTinnitusUntil = MathF.Max( LocalTinnitusUntil, Time.Now + MathF.Max( seconds, 0.1f ) * 4f );
	}
	[Sync( SyncFlags.FromHost )] public float FlashBlindUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float BurnUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float BurnRemaining { get; set; }
	[Sync( SyncFlags.FromHost )] public float FlashBlindRemaining { get; set; }
	[Sync( SyncFlags.FromHost )] public float TaserRemaining { get; set; }
	[Sync( SyncFlags.FromHost )] public float VomitRemaining { get; set; }
	[Sync( SyncFlags.FromHost )] public float TinnitusRemaining { get; set; }
	[Sync( SyncFlags.FromHost )] public int BulletWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public int StabWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public int SlashWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public int Bruises { get; set; }
	[Sync( SyncFlags.FromHost )] public int Burns { get; set; }
	[Sync( SyncFlags.FromHost )] public int ExplosionWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid PulseCheckedById { get; set; }
	[Sync( SyncFlags.FromHost )] public float PulseCheckUntil { get; set; }

	private static float SafeFinite( float v, float fallback = 0f ) => float.IsFinite( v ) ? v : fallback;
	private static bool IsFinite( Vector3 v ) => float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	// Local audio & client VFX state
	private float _nextHeartbeatSound;
	private float _nextTargetPulseSound;
	private SoundHandle _tinnitusHandle;
	private bool _wasLocalOtrub;
	private GameObject _burnFxGo;
	private int _vomitStreamTicks;
	private bool _vomitStreamBloody;
	private float _nextVomitStreamTick;

	[Rpc.Broadcast]
	internal void SpawnBloodImpactVfxRpc( Vector3 pos, Vector3 dir, float dmg )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || !IsFinite( pos ) ) return;
		var safeDir = (IsFinite( dir ) && dir.LengthSquared > 0.0001f) ? dir.Normal : Vector3.Forward;
		float safeDmg = float.IsFinite( dmg ) ? MathF.Max( dmg, 1f ) : 10f;

		// Delegate cleanly to ZBloodSystem.SpawnBloodImpactSpray (single clean spray — no duplicate FxHitFlesh smoke halo)
		ZBloodSystem.SpawnBloodImpactSpray( Scene, pos, -safeDir, safeDir, safeDmg );
	}

	[Rpc.Broadcast]
	internal void SpawnGoreVfxRpc( Vector3 pos, Vector3 burstForce, float burstSize, int meatCount, Vector3 meatForce, float meatScale )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || !IsFinite( pos ) ) return;
		if ( float.IsFinite( burstSize ) && burstSize > 0.01f )
			ZBloodSystem.SpawnGoreBurst( Scene, pos, IsFinite( burstForce ) ? burstForce : Vector3.Up * 300f, burstSize );
		if ( meatCount > 0 )
			ZBloodSystem.SpawnMeatGore( Scene, pos, Math.Clamp( meatCount, 1, 12 ), IsFinite( meatForce ) ? meatForce : Vector3.Up * 350f, float.IsFinite( meatScale ) ? meatScale : 0.7f );
	}

	[Rpc.Broadcast]
	internal void SpawnArmorSparksRpc( Vector3 pos, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || !IsFinite( pos ) ) return;
		var safeNorm = (IsFinite( normal ) && normal.LengthSquared > 0.0001f) ? normal.Normal : Vector3.Up;
		ZBloodSystem.SpawnPrefabFx( Scene, ZModels.FxSparks, pos, ZBallistics.SafeLookAt( safeNorm ), 0.6f, 0.6f );
	}

	[Rpc.Broadcast]
	internal void SpawnDecalVfxRpc( Vector3 pos, Vector3 normal, float size )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || !IsFinite( pos ) ) return;
		var safeNorm = (IsFinite( normal ) && normal.LengthSquared > 0.0001f) ? normal.Normal : Vector3.Up;
		ZBloodSystem.SpawnBloodDecal( Scene, pos, safeNorm, float.IsFinite( size ) ? Math.Clamp( size, 8f, 64f ) : 24f );
	}

	[Rpc.Broadcast]
	internal void SpawnArterialSquirtRpc( Vector3 pos, Vector3 dir, Vector3 up, float pulse, int index )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || !IsFinite( pos ) ) return;
		var safeDir = (IsFinite( dir ) && dir.LengthSquared > 0.0001f) ? dir.Normal : Vector3.Forward;
		ZBloodSystem.SpawnArterialSquirt( Scene, pos + safeDir * 4f, safeDir, up, pulse, index );
	}

	[Rpc.Broadcast]
	internal void SpawnBloodDripRpc( Vector3 pos, Vector3 vel, bool arterial, float size )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || !IsFinite( pos ) ) return;
		ZBloodSystem.DripBlood( Scene, pos, vel, arterial, size, randSpread: 0f, worldOnly: true );
	}

	[Rpc.Broadcast]
	internal void BroadcastHitFlinchRpc( float strength, string hitZone, float hitYawLocal )
	{
		if ( Application.IsDedicatedServer ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Retarget.IsValid() || (ply.Fake?.IsFaked ?? false) ) return;
		ply.Retarget.TriggerHitFlinch( strength, hitZone, hitYawLocal );
	}

	[Rpc.Broadcast]
	internal void StartBloodVomitStreamRpc( bool bloody )
	{
		if ( Application.IsDedicatedServer ) return;
		_vomitStreamTicks = 50;
		_vomitStreamBloody = bloody;
		_nextVomitStreamTick = Time.Now;
	}

	private void StopBurnFx()
	{
		if ( _burnFxGo.IsValid() ) _burnFxGo.Destroy();
		_burnFxGo = null;
	}

	private void UpdateBurnFireVfx()
	{
		if ( IsOnFire && Alive && Scene.IsValid() )
		{
			var torsoPos = GetVisualCenter();
			if ( Player.IsValid() && Player.TryGetBoneWorld( "spine_2", out var bt, out _ ) && IsFinite( bt.Position ) )
				torsoPos = bt.Position;
			if ( !_burnFxGo.IsValid() )
			{
				var prefab = ResourceLibrary.Get<PrefabFile>( ZModels.FxFire );
				if ( prefab is not null )
				{
					var go = GameObject.Clone( prefab, new CloneConfig
					{
						Transform = new Transform( torsoPos, Rotation.Identity, 0.65f ),
						StartEnabled = false
					} );
					if ( go.IsValid() )
					{
						var toDestroy = new List<Component>();
						foreach ( var rd in go.GetComponentsInChildren<RadiusDamage>( true, true ) )
						{
							if ( rd.IsValid() ) toDestroy.Add( rd );
						}
						// Strip ParticleLightRenderer (prevents up to 8 dynamic GPU lights per burning player per #451 #4)
						foreach ( var plr in go.GetComponentsInChildren<ParticleLightRenderer>( true, true ) )
						{
							if ( plr.IsValid() ) toDestroy.Add( plr );
						}
						foreach ( var c in toDestroy ) c.Destroy();
						foreach ( var pl in go.GetComponentsInChildren<PointLight>( true, true ) )
						{
							if ( pl.IsValid() ) pl.Shadows = false;
						}
						// Fade fire particles near local camera so 1P burning players stay visually readable
						foreach ( var sr in go.GetComponentsInChildren<ParticleSpriteRenderer>( true, true ) )
						{
							if ( sr.IsValid() )
							{
								sr.CameraFadeNear = MathF.Max( sr.CameraFadeNear, 14f );
								sr.CameraFadeFar = MathF.Max( sr.CameraFadeFar, 28f );
							}
						}
						go.NetworkMode = NetworkMode.Never;
						go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
						go.Tags.Add( "effect" );
						go.Enabled = true;
						_burnFxGo = go;
					}
				}
			}
			else
			{
				_burnFxGo.WorldPosition = torsoPos;
			}
		}
		else if ( _burnFxGo.IsValid() )
		{
			StopBurnFx();
		}
	}

	private void UpdateVomitStreamVfx()
	{
		if ( _vomitStreamTicks <= 0 || !Scene.IsValid() || Time.Now < _nextVomitStreamTick ) return;
		_nextVomitStreamTick = Time.Now + 0.03f;
		var ply = Player;
		if ( !ply.IsValid() || !Alive ) { _vomitStreamTicks = 0; return; }

		// Exact cl_input.lua:211-262: bone-tracked mouth squirt stream + ViewPunch(15, 0, 0) on ticks 50 & 25
		if ( !IsProxy && (_vomitStreamTicks == 50 || _vomitStreamTicks == 25) )
			ply.AddCameraPunch( new Angles( 15f, 0f, 0f ) );

		Vector3 mouthPos;
		Vector3 mouthFwd;
		if ( ply.Fake.IsValid() && ply.Fake.IsFaked )
		{
			var htx = ply.Fake.GetHeadTransform();
			mouthFwd = htx.Rotation.Forward;
			mouthPos = htx.Position + mouthFwd * 6f - htx.Rotation.Up * 2f;
		}
		else if ( ply.TryGetBoneWorld( "head", out var hbt, out _ ) && IsFinite( hbt.Position ) )
		{
			var eye = ply.GetEyeTransform();
			mouthFwd = eye.Forward;
			mouthPos = hbt.Position + mouthFwd * 6f - Vector3.Up * 2f;
		}
		else
		{
			var eye = ply.GetEyeTransform();
			mouthFwd = eye.Forward;
			mouthPos = eye.Position + mouthFwd * 6f - Vector3.Up * 3f;
		}
		float pScale = Math.Clamp( Pulse / 70f, 0.4f, 1f );
		var vel = mouthFwd * (Game.Random.Float( 55f, 125f ) * pScale) + Vector3.Down * 42f + Vector3.Random * 14f;
		ZBloodSystem.DripBlood( Scene, mouthPos, vel, _vomitStreamBloody, _vomitStreamBloody ? 1.15f : 0.7f );
		_vomitStreamTicks--;
	}

	[Rpc.Broadcast]
	internal void PlayOrgSoundRpc( string mountedPath, string fallbackSound, Vector3 pos, float volume, float pitch, float distance )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !IsFinite( pos ) || !float.IsFinite( volume ) || volume <= 0.001f ) return;
		if ( !float.IsFinite( pitch ) ) pitch = 1f;
		pitch = Math.Clamp( pitch, 0.25f, 3.0f );
		if ( !string.IsNullOrEmpty( mountedPath ) && ZGModContent.TryPlayMountedSound( mountedPath, pos, volume, pitch, distance ) )
			return;
		if ( !string.IsNullOrEmpty( fallbackSound ) )
			ZMath.PlaySound3D( fallbackSound, pos, volume, pitch );
	}


	private static Vector3 GetFaceForwardVector( ZPlayer ply )
	{
		// ZFakeRagdoll.GetHeadTransform() maps ValveBiped Head1's nose/face Right axis to Rotation.Forward.
		// Lying face-up (supine) gives faceFwd.z > 0.25f; standing gives Vector3.Zero.
		if ( ply.IsValid() && ply.Fake.IsValid() && ply.Fake.IsFaked )
			return ply.Fake.GetHeadTransform().Rotation.Forward;
		return Vector3.Zero;
	}

	private ZPlayer _cachedPlayer;
	public float GetBurnRemaining() => Networking.IsHost ? MathF.Max( 0f, BurnUntil - Time.Now ) : MathF.Max( 0f, BurnRemaining );
	public float GetFlashBlindRemaining() => Networking.IsHost ? MathF.Max( 0f, FlashBlindUntil - Time.Now ) : MathF.Max( 0f, FlashBlindRemaining );
	public float GetTaserRemaining() => Networking.IsHost ? MathF.Max( 0f, TaseredUntil - Time.Now ) : MathF.Max( 0f, TaserRemaining );
	public float GetVomitRemaining() => Networking.IsHost ? MathF.Max( 0f, VomitingUntil - Time.Now ) : MathF.Max( 0f, VomitRemaining );
	public float GetTinnitusRemaining()
	{
		float hostRem = Networking.IsHost ? MathF.Max( 0f, TinnitusUntil - Time.Now ) : MathF.Max( 0f, TinnitusRemaining );
		float localRem = MathF.Max( 0f, LocalTinnitusUntil - Time.Now );
		float rem = MathF.Max( hostRem, localRem );
		return float.IsFinite( rem ) && rem <= 120f ? rem : 0f;
	}
	public ZPlayer Player => _cachedPlayer.IsValid() ? _cachedPlayer : (_cachedPlayer = GetComponent<ZPlayer>());
	public bool IsStunned => StunUntil > Time.Now || GetTaserRemaining() > 0f;
	public bool IsLightStunned => LightStunUntil > Time.Now;
	public int BrokenRibs => (int)MathF.Round( Chest * 3f );
	public bool IsOnFire => GetBurnRemaining() > 0f;

	[Rpc.Owner]
	private void ResetOwnerTinnitusRpc()
	{
		LocalTinnitusUntil = 0f;
		ZGModContent.ResetTinnitusFactor();
		StopTinnitus( 0.1f );
	}

	private void StopTinnitus( float fade = 0.1f )
	{
		try
		{
			if ( _tinnitusHandle.IsValid() )
				_tinnitusHandle.Stop( fade );
		}
		catch { }
		_tinnitusHandle = null;
	}

	protected override void OnDisabled()
	{
		StopTinnitus( 0.1f );
		StopBurnFx();
		_vomitStreamTicks = 0;
	}

	protected override void OnDestroy()
	{
		StopTinnitus( 0f );
		StopBurnFx();
		_vomitStreamTicks = 0;
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer && !(Scene.IsValid() && Scene.IsEditor) )
		{
			UpdateBurnFireVfx();
			UpdateVomitStreamVfx();
			if ( !IsProxy && Player is { IsBot: false } )
				UpdateLocalSensoryAudio();
			else if ( Alive && !HeartStop && !CantCheckPulse && !HeadAmputated && Heartbeat > 30f
				&& ZPlayer.Local.IsValid() && PulseCheckedById == ZPlayer.Local.GameObject.Id && Time.Now < PulseCheckUntil )
				UpdateTargetPulseAudio();
		}

		Server_OnUpdate();
	}

	private Vector3 GetVisualCenter()
	{
		var p = Player;
		if ( p.IsValid() && p.Fake.IsValid() && p.Fake.IsFaked )
			return p.Fake.GetPelvisPosition() + Vector3.Up * 8f;
		return WorldPosition + Vector3.Up * 36f;
	}

	public float ComputeSpeedMultiplier( float totalWeight, float carryMass = 0f )
	{
		totalWeight = float.IsFinite( totalWeight ) ? MathF.Max( 0f, totalWeight ) : 0f;
		carryMass = float.IsFinite( carryMass ) ? MathF.Max( 0f, carryMass ) : 0f;
		float wMul = ZMath.CalculateWeight( totalWeight, 140f );
		wMul = wMul > 0.9f ? 1f : wMul / 0.9f;

		int tMask = Player.IsValid() ? Player.TourniquetMask : 0;
		float legTqPen = ((tMask & (1 << 3)) != 0 ? 0.80f : 1f) * ((tMask & (1 << 4)) != 0 ? 0.80f : 1f);

		float k = Math.Min( wMul, 1f )
			* Math.Clamp( Consciousness, 0.7f, 1f )
			* Math.Clamp( 1f - (Temperature - 38f) * 0.25f, 0.5f, 1f )
			* Math.Clamp( (Temperature - 35f) * 0.25f + 1f, 0.5f, 1f )
			* Math.Clamp( MathF.Round( Stamina ) / 120f, 0.3f, 1f )
			* Math.Clamp( 5f / (MathF.Max( Immobilization, 0f ) + 1f), 0.45f, 1f )
			* Math.Clamp( Blood / 5000f, 0.1f, 1f )
			* Math.Clamp( 10f / (MathF.Max( Shock, 0f ) + 1f), 0.45f, 1f )
			* (Math.Min( MathF.Max( Adrenaline, 0f ) / 24f, 0.3f ) + 1f)
			* Math.Clamp( (LLeg >= 0.5f ? Math.Max( 1f - LLeg, 0.6f ) : 1f) * (RLeg >= 0.5f ? Math.Max( 1f - RLeg, 0.6f ) : 1f) * (Analgesia + 1f), 0.2f, 1f )
			* (LLegDislocation ? 0.75f : 1f)
			* (RLegDislocation ? 0.75f : 1f)
			* legTqPen
			* (Pelvis >= 1f ? 0.4f : 1f)
			* Math.Clamp( 20f / (MathF.Max( Pain, 0f ) + 1f), 0.15f, 1f );

		if ( carryMass > 50f ) k *= Math.Clamp( 50f / carryMass, 0.5f, 1f );
		if ( VomitingUntil > Time.Now ) k *= 0.25f;
		if ( Superfighter ) k = Math.Max( k, 1.15f );
		if ( BerserkActive ) k = Math.Max( k, 1.45f );
		return Math.Max( k, 0.12f );
	}

	public float ComputeRecoilMultiplier()
	{
		int tMask = Player.IsValid() ? Player.TourniquetMask : 0;
		float armTqPen = ((tMask & (1 << 1)) != 0 ? 0.35f : 0f) + ((tMask & (1 << 2)) != 0 ? 0.35f : 0f);
		float arm = (LArm + RArm + 1.2f) * 0.85f + armTqPen + (LArmAmputated ? 3f : 0f) + (RArmAmputated ? 3f : 0f);
		return RecoilMul * Math.Max( arm, 0.4f );
	}

	public float ComputeReloadMultiplier()
	{
		int tMask = Player.IsValid() ? Player.TourniquetMask : 0;
		float armTqPen = ((tMask & (1 << 1)) != 0 ? 0.25f : 0f) + ((tMask & (1 << 2)) != 0 ? 0.25f : 0f);
		float div = (2f - Stamina / 180f) + MathF.Max( Pain, 0f ) / 40f + LArm / 3f + RArm / 5f + armTqPen;
		return Math.Clamp( 1f / Math.Max( div, 0.5f ), 0.35f, 1.6f );
	}

	public static string MedkitModeName( int mode ) => mode switch
	{
		0 => "Bandage",
		1 => "Painkillers",
		2 => "Tranexamic Acid (Internal)",
		3 => "Tourniquet",
		4 => "Decompression Needle",
		_ => "Bandage"
	};

	private void UpdateTargetPulseAudio()
	{
		var local = ZPlayer.Local;
		if ( !local.IsValid() || !Player.IsValid() ) return;
		if ( GetVisualCenter().Distance( local.Organism?.GetVisualCenter() ?? local.WorldPosition ) > 80f ) return;
		float bpm = Math.Clamp( Heartbeat, 1f, 600f );
		if ( Time.Now < _nextTargetPulseSound ) return;
		_nextTargetPulseSound = Time.Now + 60f / bpm;
		ZMath.PlaySound2D( ZSounds.Heartbeat, 0.85f, 0.60f );
	}

	private void UpdateLocalSensoryAudio()
	{
		if ( Otrub && !_wasLocalOtrub )
			ZNotify.PushLocal( "-", ZNotifyTone.Neutral, 1.2f, "cutoff" );
		_wasLocalOtrub = Otrub;

		// Exact cl_main.lua:790-814 heartbeat thump at pitch 0.60 (60 in Source)
		if ( Alive && !HeartStop && Heartbeat > 30f && Time.Now >= _nextHeartbeatSound )
		{
			float bpm = Math.Clamp( Heartbeat, 1f, 600f );
			_nextHeartbeatSound = Time.Now + 60f / bpm;
			float vol = Pain > 60f ? 1f
				: Heartbeat > 200f ? ((200f - 95f) / 50f + 0.12f - (Heartbeat - 200f) / 1000f)
				: Heartbeat > 95f ? ((Heartbeat - 95f) / 50f + 0.12f)
				: 0.12f;
			vol = Math.Clamp( vol, 0f, 0.7f );
			bool stationary = Player.IsValid() && Player.GetVelocity().LengthSquared < 10f;
			if ( stationary ) vol = Math.Min( vol * 1.5f, 1f );
			if ( vol > 0.01f )
				ZMath.PlaySound2D( ZSounds.Heartbeat, vol, 0.60f );
		}

		// Tinnitus ringing (cl_screeneffects.lua:569-589: tinnitus1..3.mp3, vol = min(max(rem,0)/10, 1), stays active while Alive)
		// Routed to UI mixer so ZAudioDsp's deafened low-pass on the Game mixer does not muffle the ringing.
		float tinRem = GetTinnitusRemaining();
		if ( tinRem > 0.05f && Alive )
		{
			if ( !_tinnitusHandle.IsValid() || _tinnitusHandle.Finished )
			{
				var uiMixer = Mixer.FindMixerByName( "UI" );
				var sf = ZGModContent.TryGetSoundFile( $"mount://gmod/sound/zcitysnd/real_sonar/tinnitus{Game.Random.Int( 1, 3 )}.mp3.vsnd" );
				_tinnitusHandle = sf is not null
					? Sound.PlayFile( sf )
					: (uiMixer is not null ? Sound.Play( ZSounds.Tinnitus, uiMixer ) : Sound.Play( ZSounds.Tinnitus ));
				if ( _tinnitusHandle.IsValid() && uiMixer is not null )
					_tinnitusHandle.TargetMixer = uiMixer;
			}
			if ( _tinnitusHandle.IsValid() )
			{
				_tinnitusHandle.ListenLocal = true;
				_tinnitusHandle.Volume = Math.Clamp( tinRem / 10f, 0f, 1.0f );
			}
		}
		else if ( _tinnitusHandle.IsValid() )
		{
			StopTinnitus( 0.4f );
		}
	}
}

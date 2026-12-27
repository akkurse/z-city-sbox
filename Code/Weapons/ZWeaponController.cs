namespace ZCity;

/// <summary>
/// Full Z-City weapon controller handling all 180+ items:
/// - Procedural decoupled 1P worldmodel (true barrel-aligned aim, ADS sight alignment,
///   spring recoil kick, wall collision tuck, sprint lower, reload tilt, suicide pose, laser)
/// - 3P worldmodel attached to hold_R
/// - Firearms (chamber +1, tactical/empty reload, shotgun shell reload, revolver drum,
///   M16A2 3-round burst, PTRD knockback, ammo-table runtime stats, mag check)
/// - Melee (swing, backstab 2x, block/perfect parry 0.5s, door breaching, hammer/crowbar/ram)
/// - Hands (raised fists + 3x uppercut, lowered grab/drag/throw/shove/pulse/CPR)
/// - Medicine & consumables (LMB self, RMB other/corpse, R cycle mode)
/// - Grenades (overhand/underhand, cooking, drop-on-death)
/// - Explosives & Traitor tools (IED, Claymore, SLAM, Breach, Taser, Tranquilizer, Handcuffs,
///   Poisons 1-4 & KCN, Traitor Suit, DuctTape, Jam, Extinguisher, Matches, Walkie-Talkie)
/// </summary>
public sealed partial class ZWeaponController : Component
{
	[Sync( SyncFlags.FromHost )] public bool FistsRaised { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsBlocking { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsReloading { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsSuiciding { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsCookingGrenade { get; set; }
	[Sync( SyncFlags.FromHost )] public float ReloadFinishTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float CookStartTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float NextFireTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float BlockStartTime { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedHasPinnedCarry { get; set; }
	[Sync( SyncFlags.FromHost )] public int DrumRollCounter { get; set; }
	[Sync( SyncFlags.FromHost )] public float DeployUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsExtinguisherSpraying { get; set; }
	[Sync( SyncFlags.FromHost )] public float SuppressAnimShellUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedShotgunReloading { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedInspecting { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsMatchLit { get; set; }
	public bool IsCarryPinned => SyncedHasPinnedCarry;
	[Sync( SyncFlags.FromHost )] public bool MeleeThrowHideWeapon { get; set; }
	internal bool CuffedByConsumable { get; set; }

	// Clock-skew-safe client trackers (Host Time.Now != Client Time.Now on remote joins; #590/#591)
	private float _nextModelRetryAt;
	private float _localReloadStartTime = -10f;
	private float _localShotgunReloadUntil = -10f;
	private float _localInspectUntil;
	private bool _wasSyncedInspectingLocal;
	private bool _wasSyncedShotgunReloadLocal;
	private Rigidbody _grabbedBody;
	private float _grabDist = 38f;
	private bool _grabPinned;

	private static SceneTrace IgnoreSelf( SceneTrace trace, ZPlayer ply )
	{
		if ( !ply.IsValid() ) return trace;
		trace = trace.IgnoreGameObjectHierarchy( ply.GameObject );
		if ( ply.Fake.IsValid() && ply.Fake.RagdollObject.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( ply.Fake.RagdollObject );
		if ( ply.Fake.IsValid() && ply.Fake.OldRagdollRenderer.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( ply.Fake.OldRagdollRenderer.GameObject.Root );
		return trace;
	}

	private bool IsShotgunReloadActive => Networking.IsHost
		? ShootgunReloadUntil > Time.Now
		: (SyncedShotgunReloading || _localShotgunReloadUntil > Time.Now);

	private float GetDeployRemaining( float fullDepDur )
	{
		if ( Networking.IsHost )
			return DeployUntil > Time.Now ? MathF.Min( DeployUntil - Time.Now, fullDepDur ) : MathF.Max( (_deployStartTime + fullDepDur) - Time.Now, 0f );
		return MathF.Max( (_deployStartTime + fullDepDur) - Time.Now, 0f );
	}

	private float GetReloadRemaining()
	{
		float dur = MathF.Max( ReloadDuration, 0.1f );
		if ( Networking.IsHost )
			return MathF.Max( ReloadFinishTime - Time.Now, 0f );
		if ( _localReloadStartTime <= 0f ) return 0f;
		return MathF.Max( (_localReloadStartTime + dur) - Time.Now, 0f );
	}

	private float GetInspectRemaining()
	{
		if ( Networking.IsHost )
			return MathF.Max( InspectUntil - Time.Now, 0f );
		return MathF.Max( _localInspectUntil - Time.Now, 0f );
	}

	// Local UI feedback for mag-check & weapon selector fade
	public static float MagCheckShowUntil { get; set; }
	public static string MagCheckText { get; set; } = "";
	public static int MagCheckBars { get; set; }
	public static int MagCheckSpareMags { get; set; }
	public static float SelectorShowUntil { get; set; }

	// Unified world-space weapon renderer (rendered in BOTH 1P & 3P — true Homigrad/Z-City TPIK!)
	private GameObject _wepModelGo;
	private SkinnedModelRenderer _wepRenderer;
	private PointLight _muzzleLight;
	private float _muzzleLightUntil;
	private SpotLight _attFlashlight;
	private GameObject _attSightGo;
	private GameObject _attBarrelGo;
	private GameObject _attGripGo;
	private GameObject _attLaserGo;
	private string _loadedModelWeaponId = "";
	private bool _loadedAttValid;
	private string _loadedAttOptic = "";
	private string _loadedAttBarrel = "";
	private string _loadedAttGrip = "";
	private string _loadedAttLaser = "";
	private float _nextAttRetryAt;
	private int _loadedGModGen = -1;
	private int _modelBuildGen;
	private int _attBuildGen;
	private bool _usingMountedModel;
	private bool _isSubstitutedModel;
	private ZGModWeaponAsset _curAsset;
	private bool _hasAuthoredGrip;
	private Transform _wepRhBind;
	private Transform _wepLhBind;
	private Vector3 _gunMins;
	private Vector3 _gunMaxs;
	private Vector3 _gunCenter;
	private float _barrelZ;
	private float _railZ;
	private float _handguardBottomZ;
	public static bool DebugForceAds { get; set; }

	// Pooled shell casings (self-pruning List so destroyed shells never retain Scene refs)
	private static readonly List<GameObject> ActiveShells = new();
	private const int MaxShells = 32;

	internal static void UnregisterShell( GameObject go )
	{
		if ( go is not null ) ActiveShells.Remove( go );
	}

	// 1P procedural spring state
	private float _adsBlend;
	public float AdsBlend => _adsBlend;
	private float _recoilKickBack;
	private float _recoilKickPitch;
	private float _wallTuck;
	private float _swingAnim;
	private float _sprintBlend;
	private float _suicideBlend;
	private int _sprayCount;
	private float _lastShotTime;
	private int _burstRemaining;
	private bool _dryFiredWhileHeld;
	private float _lastPunchTime;
	private float _nextCprTime;
	private float _nextExtinguishTick;
	private float _nextExtinguishSync;
	private float _nextCycleHintTime;
	private float _lastBlockEndTime = -10f;
	private readonly HashSet<ZWeaponItem> _manualCyclePending = new();
	private readonly HashSet<ZWeaponItem> _spentCasingInChamber = new();
	private bool _reloadHeld;
	private bool _lastLocalReloadHeld;
	private string _prevWeaponId = "";
	private string _holsterAnimPrevId = "";
	private Vector3 _holsterAnimStartPos;
	private Angles _holsterAnimStartAng;
	private float _holsterAnimCapturedAt = -10f;
	private bool _seedDeployOffsetOnNextFrame;
	private float _lastWeaponSwitchAt = -10f;
	private float _pendingDeploySndAt;
	private string _pendingDeploySndPath = "";
	private float _pendingDeploySndPitch = 1f;
	private float _barrelSmokeUntil;
	private float _nextBarrelSmokeAt;
	private bool _wasAliveHost = true;
	private float _afterDeathShotAt;
	private bool _hasDeathShotPose;
	private Vector3 _deathShotPos;
	private Vector3 _deathShotDir;
	private bool _revolverDumpedThisReload;
	private readonly Dictionary<ZWeaponItem, int> _doubleBarrelShots = new();
	private bool _doubleBarrelEjectedThisReload;
	private float _holdActionProgress;
	private string _holdActionWeaponId = "";
	private float _holdActionNextSfx;
	private float _pendingRemoteDetAt;
	private Guid _pendingRemoteDetId;
	private ZWeaponItem _pendingRemoteDetItem;
	private ZWeaponItem _pendingRemoveGrenadeItem;
	private float _pendingRemoveGrenadeAt;
	private bool _pendingSwitchToHandsAfterGrenade;
	private float _armedPipebombFuse;
	private SoundHandle _extLoopHandle;
	private bool _wasExtinguisherSpraying;
	private ZGrappleHookEntity _activeGrappleHook;
	private float _grappleDist = 320f;
	private float _nextGrappleSfx;
	private float _iedPlantUntil;
	private float _matchLitUntil;
	private float _nextMatchPassiveTick;
	private float _nextModeToggleAt;
	private float _nextRadioToggleAt;
	private float _nextBugbaitSqueezeAt;
	private bool _shotgunXmEmptyStart;
	private bool _shotgunKs23Start;
	private bool _shotgunChainCycle;

	[Rpc.Host]
	private void SetReloadHeldRpc( bool held )
	{
		Server_SetReloadHeld( held );
	}

	[Rpc.Host]
	private void RequestPrimaryPressedRpc( int shotSeq, Angles eye )
	{
		HostPrimaryPressed( shotSeq, eye );
	}

	[Rpc.Host]
	private void RequestFireShotRpc( int shotSeq, Angles eye, Vector3 muzzlePos, Vector3 muzzleDir, bool hasMuzzle, bool aiming, float lean, bool crouch, float clientViewTime, bool predictedWorldImpact )
	{
		Server_RequestFireShot( shotSeq, eye, muzzlePos, muzzleDir, hasMuzzle, aiming, lean, crouch, clientViewTime, predictedWorldImpact );
	}

	[Rpc.Host]
	private void RequestPrimaryReleasedRpc()
	{
		Server_RequestPrimaryReleased();
	}

	[Rpc.Host]
	private void RequestSecondaryPressedRpc()
	{
		Server_RequestSecondaryPressed();
	}

	[Rpc.Host]
	private void RequestSecondaryReleasedRpc()
	{
		Server_RequestSecondaryReleased();
	}

	[Rpc.Host]
	public void RequestToggleRevolverSlotRpc( int slot )
	{
		Server_RequestToggleRevolverSlot( slot );
	}

	[Rpc.Broadcast]
	private void BroadcastMatchStrikeRpc()
	{
		if ( Application.IsDedicatedServer ) return;
		_matchStrikeUntil = Time.Now + 0.36f;
	}

	[Rpc.Broadcast]
	private void BroadcastMeleeThrowAnimRpc( string weaponId, float releaseDelay, float totalDur )
	{
		if ( Application.IsDedicatedServer ) return;
		_meleeThrowStart = Time.Now;
		_meleeThrowReleaseDelay = MathF.Max( releaseDelay, 0.05f );
		_meleeThrowDur = MathF.Max( totalDur, 0.15f );
		_meleeThrowIsSpear = ZThrownMeleeProp.IsSpearWeapon( weaponId );
	}
	private ZPlayer _cachedPlayer;
	public ZPlayer Player => _cachedPlayer.IsValid() ? _cachedPlayer : (_cachedPlayer = GetComponent<ZPlayer>());

	private float GetFirearmDeployDuration( ZWeaponDef def, ZWeaponExact ex )
	{
		float ergo = ex?.Ergonomics > 0.05f ? ex.Ergonomics : Math.Clamp( def?.Ergonomics ?? 1f, 0.4f, 2f );
		float rawDep = ex?.CooldownDeploy > 0.05f ? ex.CooldownDeploy : 1.0f;
		return Math.Clamp( rawDep / MathF.Max( ergo, 0.25f ), 0.35f, 1.5f );
	}

	private void CapturePreSwitchVisualState( ZPlayer ply, string prevWeaponId, ZWeaponDef newDef )
	{
		if ( !string.IsNullOrEmpty( prevWeaponId ) && _wepModelGo.IsValid() )
		{
			_holsterAnimPrevId = prevWeaponId;
			_holsterAnimStartPos = _wepModelGo.WorldPosition;
			_holsterAnimStartAng = _wepModelGo.WorldRotation.Angles();
			_holsterAnimCapturedAt = Time.Now;
		}
		CaptureCameraSwitchBlend();
		ply?.Retarget?.NotifyWeaponSwitch( newDef is { IsFirearm: true } ? 0.28f : 0.22f );
		_seedDeployOffsetOnNextFrame = newDef is { IsFirearm: true };
		_lastWeaponSwitchAt = Time.Now;
	}

	public void OnActiveWeaponChanged()
	{
		string preSwitchModelId = _loadedModelWeaponId;
		CapturePreSwitchVisualState( Player, preSwitchModelId, Player?.Inventory?.ActiveDef );
		if ( Networking.IsHost && Player.IsValid() )
		{
			FlushPendingGrenadeRemoval( Player, selectHands: false );
			FlushPendingMeleeThrow( Player, selectHands: false );
			ExtinguishHeldMatch( Player, dropOnGround: false, silent: true );
			if ( GrenadeReady || IsCookingGrenade )
				ThrowCookedGrenade( Player, 0f, switchToHands: false );
			ReleaseGrappleHook( Player, silent: true );
		}
		_meleeThrowStart = -10f;
		_meleeThrowDur = 0f;
		_matchStrikeUntil = -10f;
		DestroyHeldMatchVisual();
		IsExtinguisherSpraying = false;
		_wasExtinguisherSpraying = false;
		IsReloading = false;
		if ( IsBlocking ) { IsBlocking = false; _lastBlockEndTime = Time.Now; }
		IsSuiciding = false;
		IsCookingGrenade = false;
		ResetGrenadeState();
		_meleeInAttack = false;
		_meleeHitConsumed = false;
		_meleeWeaponId = "";
		_shotgunPhase = 0;
		ShootgunReloadUntil = 0f;
		if ( Networking.IsHost )
		{
			SyncedShotgunReloading = false;
			SyncedInspecting = false;
		}
		_localReloadStartTime = -10f;
		_localShotgunReloadUntil = -10f;
		_localInspectUntil = 0f;
		_wasSyncedInspectingLocal = false;
		_wasSyncedShotgunReloadLocal = false;
		_burstRemaining = 0;
		_localBurstRemaining = 0;
		_dryFiredWhileHeld = false;
		_suppressorHeat = 0f;
		_barrelSmokeUntil = 0f;
		_holdActionProgress = 0f;
		_holdActionWeaponId = "";
		_revolverDumpedThisReload = false;
		_doubleBarrelEjectedThisReload = false;
		_pendingDeploySndAt = 0f;
		_doorCutTarget = null;
		_doorCutProgress = 0f;
		_deployStartTime = Time.Now;
		_adsK = 0f;
		_eyeSpray = Angles.Zero;
		_eyeSprayVel = Angles.Zero;
		_sprayAngles = Angles.Zero;
		_delayedVp2.Clear();
		_delayedVp1.Clear();
		ResetReloadTrackers();
		// Pinned carryent2 persists across weapon switches (weapon_hands_sh.lua:1758)!
		if ( !_grabPinned ) ReleaseGrab();
		if ( Player?.IsLocalHuman == true )
		{
			// Exact cl_weapon_selector.lua:292: 0.25s confirm collapse when !FastSwitch, 3.5s when FastSwitch
			SelectorShowUntil = ZConVars.FastSwitch ? Time.Now + 3.5f : Time.Now + 0.25f;
			MagCheckShowUntil = 0f;
			_adsBlend = 0f;
			ZGModContent.PlayRandomMountedSound( ZGModAssets.ConfirmSpins, null, 0.35f, Game.Random.Float( 0.94f, 1.06f ) );
		}
		if ( Networking.IsHost && Player.IsValid() )
		{
			var newDef = Player.Inventory?.ActiveDef;
			string newId = newDef?.Id ?? "";
			ZWeaponExactData.TryGet( newId, out var depEx );

			// Reset pistol-only postures (7/8) when switching to non-pistol (#191)
			if ( Player.WeaponPosture is 7 or 8 && !IsPistolHold( newDef, depEx ) )
				Player.WeaponPosture = 0;

			// Exact CooldownDeploy / Ergonomics deploy lock (sh_holster_deploy.lua:88)
			float depDur = newDef is { IsFirearm: true } ? GetFirearmDeployDuration( newDef, depEx ) : 0.25f;
			DeployUntil = Time.Now + depDur;

			// Broadcast previous weapon's HolsterSnd (#182, #234)
			if ( !string.IsNullOrEmpty( _prevWeaponId ) && _prevWeaponId != newId && ZWeaponExactData.TryGet( _prevWeaponId, out var prevEx ) )
			{
				if ( prevEx.HolsterSnd is { } hs && !string.IsNullOrEmpty( hs.Path ) )
				{
					float hp = hs.PitchMin > 1f ? Game.Random.Float( hs.PitchMin, MathF.Max( hs.PitchMin, hs.PitchMax ) ) * 0.01f : 1f;
					BroadcastRawSoundRpc( hs.Path, Player.GetEyeTransform().Position, 0.38f, hp );
				}
			}
			_prevWeaponId = newId;

			// Schedule delayed DeploySnd at depDur * 0.4f (sv_holster_deploy.lua:93-101 — also lets RebuildWeaponModels preload first!)
			if ( depEx?.DeploySnd is { } ds && !string.IsNullOrEmpty( ds.Path ) )
			{
				_pendingDeploySndPath = ds.Path;
				_pendingDeploySndPitch = ds.PitchMin > 1f ? Game.Random.Float( ds.PitchMin, MathF.Max( ds.PitchMin, ds.PitchMax ) ) * 0.01f : 1f;
				_pendingDeploySndAt = Time.Now + MathF.Max( depDur * 0.4f, 0.08f );
			}
			else if ( newDef is { Category: ZWeaponCategory.Medicine or ZWeaponCategory.Consumable } )
			{
				string mSnd = newDef.Id is "weapon_painkillers" or "weapon_betablock"
					? "snd_jack_hmcd_pillsbounce.wav"
					: (newDef.Category == ZWeaponCategory.Consumable ? "snd_jack_hmcd_foodbounce.wav" : "physics/body/body_medium_impact_soft5.wav");
				_pendingDeploySndPath = "";
				_pendingDeploySndAt = 0f;
				BroadcastRawSoundRpc( mSnd, Player.GetEyeTransform().Position, 0.36f, 1f );
			}
			else if ( newDef is not null && newDef.Category != ZWeaponCategory.Hands )
			{
				_pendingDeploySndPath = "";
				_pendingDeploySndAt = 0f;
				BroadcastSound3DRpc( ZSounds.GunFoley, Player.GetEyeTransform().Position, 0.35f, 1f );
			}
		}
		if ( Player.IsValid() && Player.Inventory.IsValid() )
		{
			var activeDef = Player.Inventory.ActiveDef;
			string activeId = activeDef?.Id ?? "";
			if ( _loadedModelWeaponId != activeId || _loadedGModGen != ZGModContent.IndexGeneration )
				RebuildWeaponModels( activeDef, Player.Inventory.ActiveItem );
		}
	}

	public static void ClearStaticPools()
	{
		for ( int i = ActiveShells.Count - 1; i >= 0; i-- )
		{
			var go = ActiveShells[i];
			try { if ( go.IsValid() ) go.Destroy(); } catch { }
		}
		ActiveShells.Clear();
		while ( ActiveMags.Count > 0 )
		{
			var go = ActiveMags.Dequeue();
			try { if ( go.IsValid() ) go.Destroy(); } catch { }
		}
	}

	partial void OnControllerDisabledCleanup()
	{
		if ( _extLoopHandle.IsValid() )
		{
			_extLoopHandle.Stop( 0.12f );
			_extLoopHandle = null;
		}
	}

	protected override void OnDestroy()
	{
		_modelBuildGen++;
		_attBuildGen++;
		if ( _extLoopHandle.IsValid() )
		{
			_extLoopHandle.Stop( 0.12f );
			_extLoopHandle = null;
		}
		if ( _activeGrappleHook.IsValid() )
		{
			if ( Networking.IsHost ) _activeGrappleHook.GameObject.Destroy();
			_activeGrappleHook = null;
		}
		ReleaseGrab();
		_armedGrenadeItem = null;
		_armedGrenadeId = "";
		_pendingRemoveGrenadeItem = null;
		_pendingSwitchToHandsAfterGrenade = false;
		_meleeHitEnts.Clear();
		_meleeFxHitEnts.Clear();
		_manualCyclePending.Clear();
		_spentCasingInChamber.Clear();
		_doubleBarrelShots.Clear();
		_delayedVp2.Clear();
		_delayedVp1.Clear();
		if ( _wepModelGo.IsValid() ) _wepModelGo.Destroy();
		DestroyHeldMatchVisual();
		DestroyHolsteredAndExchange();
		CleanupOpticResources();
	}

	// Client-side zero-latency firearm shot prediction (eliminates RTT input lag on dedicated servers)
	private float _localPredictNextFireTime;
	private int _localPredictSprayCount;
	private float _localPredictLastShotAt = -10f;
	private int _localPredictedClipSpent;
	private int _lastObservedTotalRounds = -1;
	private float _localPredictedSpentExpiresAt;
	private int _localBurstRemaining;
	private int _suppressServerAutoFxCount;
	private int _suppressServerRecoilCount;
	private float _predictSuppressExpiresAt;
	private int _localShotSeq;
	private readonly HashSet<int> _predictedShotFxSeqs = new();
	private readonly HashSet<int> _predictedShotRecoilSeqs = new();

	private void ResetLocalShotPrediction()
	{
		_localPredictNextFireTime = 0f;
		_localPredictSprayCount = 0;
		_localPredictLastShotAt = -10f;
		_localPredictedClipSpent = 0;
		_lastObservedTotalRounds = -1;
		_localPredictedSpentExpiresAt = 0f;
		_localBurstRemaining = 0;
		_suppressServerAutoFxCount = 0;
		_suppressServerRecoilCount = 0;
		_predictSuppressExpiresAt = 0f;
		_predictedShotFxSeqs.Clear();
		_predictedShotRecoilSeqs.Clear();
	}

	private int SyncLocalPredictedRounds( ZWeaponDef def, ZWeaponItem item )
	{
		if ( def is null || item is null ) return 0;
		bool usesChamber = def.SupportsChamber && !(_curExact?.OpenBolt ?? false) && !(def.IsRevolver && def.Id != "weapon_osapb");
		int totalRounds = item.Clip + (usesChamber && item.Chambered ? 1 : 0);
		if ( _lastObservedTotalRounds < 0 )
		{
			_lastObservedTotalRounds = totalRounds;
			_localPredictedClipSpent = 0;
		}
		else if ( totalRounds != _lastObservedTotalRounds )
		{
			int delta = _lastObservedTotalRounds - totalRounds;
			_localPredictedClipSpent = delta > 0 ? Math.Max( 0, _localPredictedClipSpent - delta ) : 0;
			_lastObservedTotalRounds = totalRounds;
		}
		if ( _localPredictedClipSpent > 0 && Time.Now > _localPredictedSpentExpiresAt )
			_localPredictedClipSpent = 0;
		return totalRounds;
	}

	private int AllocatePredictedShotSeq()
	{
		int seq = ++_localShotSeq;
		_predictedShotFxSeqs.Add( seq );
		_predictedShotRecoilSeqs.Add( seq );
		if ( _predictedShotFxSeqs.Count > 64 )
		{
			int minSeq = _localShotSeq - 32;
			_predictedShotFxSeqs.RemoveWhere( s => s < minSeq );
			_predictedShotRecoilSeqs.RemoveWhere( s => s < minSeq );
		}
		return seq;
	}

	private bool TryConsumePredictedSuppression( ref int counter )
	{
		if ( Networking.IsHost || Player?.IsLocalHuman != true ) return false;
		if ( Time.Now > _predictSuppressExpiresAt )
		{
			_suppressServerAutoFxCount = 0;
			_suppressServerRecoilCount = 0;
			return false;
		}
		if ( counter > 0 )
		{
			counter--;
			return true;
		}
		return false;
	}

	private bool TryPredictLocalFirearmShot(
		ZPlayer ply, ZWeaponDef def, ZWeaponItem item,
		out int outShotSeq, out Angles outPreEye, out Vector3 outMuzzlePos, out Vector3 outMuzzleDir,
		out bool outHasMuzzle, out bool outAiming, out float outLean, out bool outCrouch,
		out float outViewTime, out bool outPredictedWorldImpact )
	{
		outShotSeq = 0;
		outPreEye = default;
		outMuzzlePos = default;
		outMuzzleDir = default;
		outHasMuzzle = false;
		outAiming = false;
		outLean = 0f;
		outCrouch = false;
		outViewTime = 0f;
		outPredictedWorldImpact = false;

		if ( Networking.IsHost || !ply.IsValid() || !ply.IsLocalHuman || !ply.Organism.IsValid() ) return false;
		if ( def is null || !def.IsFirearm || def.Id == "weapon_taser" || item is null ) return false;
		if ( IsReloading || IsShotgunReloadActive || IsSuiciding || item.FireMode == ZFireMode.Safe ) return false;
		if ( Time.Now < _localPredictNextFireTime ) return false;
		if ( !ply.Organism.Alive || ply.Organism.Otrub || ply.Organism.Handcuffed || !ply.Organism.CanMove ) return false;
		if ( ply.Organism.RArmAmputated && def.TwoHanded ) return false;
		if ( ZGameManager.Current?.IsAttackLocked == true ) return false;

		var rigEx = _rigExact ?? _curExact;
		float depDur = GetFirearmDeployDuration( def, rigEx );
		if ( GetDeployRemaining( depDur ) > 0f ) return false;

		bool faked = ply.Fake?.IsFaked ?? false;
		if ( !faked && ply.NetInputUse ) return false;
		if ( faked && (!def.WorkWithFake || !IsFakeWeaponInUse( ply ) || ply.Fake.Power < 0.4f || ply.Organism.Consciousness < 0.4f) ) return false;
		if ( IsWeaponSprinting( ply, ignoreAimToShoot: false ) ) return false;

		var ammo = ZAmmoDatabase.Get( def.AmmoType );
		if ( ammo.IsBlank || string.Equals( ammo.Key, "12/70blank", StringComparison.OrdinalIgnoreCase ) ) return false;

		if ( def.IsRevolver && def.Id != "weapon_osapb" && item.Drum is { Length: > 0 } && item.Drum[0] != 1 )
			return false;

		bool manualCycle = IsManualCycle( def );
		if ( manualCycle )
		{
			bool usesChamberManual = def.SupportsChamber && !(_curExact?.OpenBolt ?? false);
			if ( usesChamberManual && !item.Chambered ) return false;
			if ( _localPredictedClipSpent > 0 ) return false;
		}

		int totalRounds = SyncLocalPredictedRounds( def, item );
		if ( totalRounds - _localPredictedClipSpent <= 0 ) return false;

		float rawWait = def.Id is "weapon_doublebarrel" or "weapon_doublebarrel_short"
			? 0f
			: (_curExact?.Wait > 0.005f ? _curExact.Wait : def.FireDelay);
		_localPredictNextFireTime = Time.Now + MathF.Max( rawWait * 1.1f, 0.03f );
		_localPredictedClipSpent++;
		_localPredictedSpentExpiresAt = Time.Now + 0.65f;

		if ( Time.Now - _localPredictLastShotAt > rawWait * 1.1f + 0.3f )
			_localPredictSprayCount = 0;
		_localPredictSprayCount++;
		_localPredictLastShotAt = Time.Now;

		// Capture pre-recoil shot state and compute 0-frame-lag physical barrel pose BEFORE applying recoil
		Angles preEye = ply.LocalEyeAngles;
		bool aimingNow = ply.EffectiveAiming;
		float leanNow = ply.LocalLean;
		bool crouchNow = !faked && ply.Controller.IsValid() ? ply.Controller.IsDucking : ply.IsCrouching;
		float viewTime = ZGameManager.Current?.GetEstimatedRenderedServerTime() ?? 0f;

		bool hasMuzzle = RefreshFirearmPoseForShot( ply, def, item, preEye, aimingNow, leanNow, crouchNow, out var muzzlePos, out var muzzleDir );
		bool isSuppressed = (item.Suppressed || def.Suppressed || IsIntegrallySuppressed( def.Id ))
			&& def.Id is not ("weapon_tmp" or "weapon_hg_crossbow" or "weapon_hg_bow");
		bool hasBarrelSup = !string.IsNullOrEmpty( item.BarrelId ) && item.BarrelId.Contains( "supressor", StringComparison.OrdinalIgnoreCase );
		var fxMuzzlePos = hasBarrelSup ? (muzzlePos + muzzleDir * 10f) : muzzlePos;

		float rawDmg = (ammo.Damage > 0f ? ammo.Damage : (def.DamageOverride ?? 25f)) * GetDamageMultiplier( def.Id );
		float wepForce = _curExact?.Force > 0.1f ? _curExact.Force : (def.ForceOverride ?? ammo.Force);
		float ammoForce = ammo.Force > 0f ? ammo.Force : wepForce;
		int pellets = ammo.NumPellets > 0 ? ammo.NumPellets : (def.PelletsOverride ?? 1);
		if ( pellets <= 0 ) pellets = (def.Category == ZWeaponCategory.Shotgun && ammo.IsBuckshot) ? 8 : 1;

		bool autoEject = !manualCycle && !(def.IsRevolver && def.Id != "weapon_osapb") && def.Category != ZWeaponCategory.Launcher
			&& def.Id is not ("weapon_hg_bow" or "weapon_hg_crossbow" or "weapon_doublebarrel" or "weapon_doublebarrel_short" or "weapon_tranquilizer" or "weapon_osapb" or "weapon_flintlock" or "weapon_musket");
		string shellKey = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
		float muzzleScale = GetCaliberMuzzleScale( def, ammo, isSuppressed );
		var eye = ply.GetEyeTransform();

		// Anti-wall-clip bullet start matching authoritative ballistics
		var (_, backPt, _) = ZMath.DistanceToLine( muzzlePos, muzzlePos - muzzleDir * 50f, eye.Position );
		var clipTr = IgnoreSelf( Scene.Trace.Ray( backPt, muzzlePos ), ply )
			.WithoutTags( "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
		Vector3 bulletSrc = clipTr.Hit
			? (clipTr.Distance > 2.5f ? (clipTr.HitPosition - clipTr.Direction * 2.5f) : backPt)
			: muzzlePos;

		// Instant 0ms local audio, muzzle flash, casing, flinch, and fire animation
		_suppressorHeat = MathF.Min( _suppressorHeat + 0.2f, 60f );
		_lastShotTime = Time.Now;
		ZGModContent.PlayWeaponFireLayered( Scene, def.Id, isSuppressed, fxMuzzlePos, ammoForce, pellets, def.FireSound ?? "" );
		TriggerMuzzleFlashLocal( fxMuzzlePos, muzzleDir, isSuppressed, muzzleScale );
		if ( autoEject )
		{
			if ( _wepRenderer.IsValid() )
				EjectShellFromWeapon( ply, def, eye.Right, shellKey );
			else
				SpawnShellCasing( fxMuzzlePos - eye.Right * 2f, eye.Right, Rotation.Random, shellKey, def.Category == ZWeaponCategory.Shotgun );
		}
		ply.Retarget?.TriggerShootFlinch( ammoForce, pellets );
		PlayWeaponAnimKeyLocal( "fire", 0f, false, false, 0.01f );

		// Instant 0ms physical-barrel tracer & static world impact FX/audio (blood/damage stays authoritative)
		string ammoKey = (ammo.Key ?? def.AmmoType ?? "").ToLowerInvariant().Replace( " ", "" );
		bool isBlankOrFlash = ammoKey is "9mmpakblank" or "9mmpakflashdefense" or "18x45mmflashdefense" or "23x75zvezda";
		bool isLauncherOrSlow = (def.Category == ZWeaponCategory.Launcher && def.Id != "weapon_ags_30_handheld")
			|| def.Id is "weapon_ags_30_handheld" or "weapon_hg_crossbow" or "weapon_hg_bow";
		bool willUsePhys = !isBlankOrFlash && def.Id != "weapon_zoraki"
			&& (ZConVars.PhysBullets || ammo.IsExplosive || isLauncherOrSlow);
		bool canPredictWorldImpact = !willUsePhys && !isBlankOrFlash && !ammo.IsRubber
			&& !ammo.IsTranquilizer && def.Id != "weapon_tranquilizer" && ammoKey != "blood";

		bool predictedWorld = false;
		if ( !willUsePhys && !isBlankOrFlash )
		{
			var impTr = IgnoreSelf( Scene.Trace.Ray( bulletSrc, bulletSrc + muzzleDir * 8000f ), ply )
				.WithoutTags( "trigger", "effect", "pickup", "weapon", "localweapon" )
				.Run();
			Vector3 impEnd = impTr.Hit ? impTr.HitPosition : bulletSrc + muzzleDir * 8000f;
			if ( impTr.Hit && canPredictWorldImpact )
			{
				bool hitFlesh = impTr.GameObject.IsValid()
					&& (impTr.GameObject.Tags.Has( "player" )
						|| impTr.GameObject.Tags.Has( "ragdoll" )
						|| impTr.GameObject.Tags.Has( "corpse" )
						|| impTr.GameObject.GetComponentInParent<ZPlayer>().IsValid()
						|| impTr.GameObject.GetComponentInParent<ZRagdollBridge>().IsValid()
						|| impTr.GameObject.GetComponentInParent<ZCorpse>().IsValid());
				if ( !hitFlesh )
				{
					ZBallistics.GetSurfaceHardness( impTr.Surface, out string hitSnd, out string hitFx, out _, out _, out bool isMetal );
					if ( !string.IsNullOrEmpty( hitSnd ) )
						ZMath.PlaySound3D( hitSnd, impTr.HitPosition, 0.72f, Game.Random.Float( 0.9f, 1.12f ) );
					if ( !string.IsNullOrEmpty( hitFx ) )
						ZBloodSystem.SpawnPrefabFx( Scene, hitFx, impTr.HitPosition + impTr.Normal * 0.5f, ZBallistics.SafeLookAt( impTr.Normal ), 0.65f, 1.5f );
					if ( isMetal )
						ZBloodSystem.SpawnSparkBurst( Scene, impTr.HitPosition + impTr.Normal * 0.5f, ZBallistics.SafeLookAt( impTr.Normal ), 0.7f, heavy: false, lifetime: 0.7f );
					predictedWorld = true;
				}
			}
			float localTracerChance = pellets > 1 ? 0.35f : 0.75f;
			if ( Game.Random.Float() < localTracerChance )
				ZBloodSystem.SpawnTracer( Scene, fxMuzzlePos, impEnd, 25000f, 150f );
		}

		// Apply recoil AFTER capturing pre-recoil view/barrel state
		ApplyPrimarySpreadLocal( ply, def, item, rawDmg, wepForce, ammoForce, pellets, _localPredictSprayCount );

		outShotSeq = AllocatePredictedShotSeq();
		outPreEye = preEye;
		outMuzzlePos = muzzlePos;
		outMuzzleDir = muzzleDir;
		outHasMuzzle = hasMuzzle;
		outAiming = aimingNow;
		outLean = leanNow;
		outCrouch = crouchNow;
		outViewTime = viewTime;
		outPredictedWorldImpact = predictedWorld;
		return true;
	}

	public void PredictLocalReload()
	{
		if ( Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.IsLocalHuman || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) return;
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is not { IsFirearm: true } || item is null || IsReloading || IsSuiciding ) return;
		if ( item.Clip >= def.ClipSize || (ply.Inventory?.GetAmmo( def.AmmoType ) ?? 0) <= 0 ) return;
		if ( Time.Now - _localReloadStartTime < 0.4f ) return;
		_localReloadStartTime = Time.Now;
		PlayWeaponAnimKeyLocal( item.Clip <= 0 ? "reload_empty" : "reload", 0f, false, false, 0.02f );
	}

	public void LocalPrimaryPressed()
	{
		var ply = Player;
		if ( !Networking.IsHost && ply.IsValid() && ply.IsLocalHuman )
		{
			var def = ply.Inventory?.ActiveDef;
			var item = ply.Inventory?.ActiveItem;
			if ( def is { IsFirearm: true } && def.Id != "weapon_taser" && item is not null
				&& TryPredictLocalFirearmShot( ply, def, item, out int shotSeq, out var preEye, out var mPos, out var mDir, out bool hasMuzzle, out bool aiming, out float lean, out bool crouch, out float viewTime, out bool predWorld ) )
			{
				RequestFireShotRpc( shotSeq, preEye, mPos, mDir, hasMuzzle, aiming, lean, crouch, viewTime, predWorld );
				_localBurstRemaining = item.FireMode == ZFireMode.Burst ? 2 : 0;
				return;
			}
			_localBurstRemaining = 0;
			Angles eyeFallback = ply.LocalEyeAngles;
			ply.FlushClientInputPacket( force: true );
			RequestPrimaryPressedRpc( 0, eyeFallback );
			return;
		}
		Angles eye = ply.IsValid() ? ply.LocalEyeAngles : Angles.Zero;
		ply?.FlushClientInputPacket( force: true );
		RequestPrimaryPressedRpc( 0, eye );
	}
	public void LocalPrimaryReleased()
	{
		_localBurstRemaining = 0;
		RequestPrimaryReleasedRpc();
	}
	public void LocalSecondaryPressed() => RequestSecondaryPressedRpc();
	public void LocalSecondaryReleased() => RequestSecondaryReleasedRpc();

	protected override void OnUpdate()
	{
		var ply = Player;
		if ( !ply.IsValid() ) return;
		ply.Inventory?.EnsureClientSynced();
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;

		if ( Networking.IsHost )
		{
			bool sgNow = ShootgunReloadUntil > Time.Now;
			if ( SyncedShotgunReloading != sgNow ) SyncedShotgunReloading = sgNow;
			bool inspNow = InspectUntil > Time.Now;
			if ( SyncedInspecting != inspNow ) SyncedInspecting = inspNow;
		}
		else
		{
			if ( SyncedInspecting && !_wasSyncedInspectingLocal )
				_localInspectUntil = Time.Now + 5f;
			else if ( !SyncedInspecting )
				_localInspectUntil = 0f;
			_wasSyncedInspectingLocal = SyncedInspecting;

			if ( SyncedShotgunReloading && !_wasSyncedShotgunReloadLocal )
				_localShotgunReloadUntil = MathF.Max( _localShotgunReloadUntil, Time.Now + 0.9f );
			else if ( !SyncedShotgunReloading )
				_localShotgunReloadUntil = 0f;
			_wasSyncedShotgunReloadLocal = SyncedShotgunReloading;
		}

		string curId = def?.Id ?? "";
		bool missingActiveModel = def is not null && def.Category != ZWeaponCategory.Hands
			&& !string.IsNullOrEmpty( def.WorldModel )
			&& (!_wepModelGo.IsValid() || !_wepRenderer.IsValid() || _wepRenderer.Model is null);
		if ( _loadedModelWeaponId != curId || _loadedGModGen != ZGModContent.IndexGeneration
			|| (missingActiveModel && Time.Now >= _nextModelRetryAt) )
		{
			bool hadPrevWeapon = !string.IsNullOrEmpty( _loadedModelWeaponId );
			bool switchedWeapon = _loadedModelWeaponId != curId;
			if ( switchedWeapon && hadPrevWeapon )
				CapturePreSwitchVisualState( ply, _loadedModelWeaponId, def );
			RebuildWeaponModels( def, item );
			if ( switchedWeapon && !Networking.IsHost )
			{
				// Avoid false deploy-holster lock on late-joining clients inspecting an already-equipped player (#590/#591)
				_deployStartTime = hadPrevWeapon ? Time.Now : -10f;
				_adsK = 0f;
				_adsBlend = 0f;
				_suppressorHeat = 0f;
				_barrelSmokeUntil = 0f;
				_eyeSpray = Angles.Zero;
				_eyeSprayVel = Angles.Zero;
				_sprayAngles = Angles.Zero;
				_delayedVp2.Clear();
				_delayedVp1.Clear();
				_localReloadStartTime = -10f;
				_localShotgunReloadUntil = -10f;
				_localInspectUntil = 0f;
				_wasSyncedInspectingLocal = false;
				_wasSyncedShotgunReloadLocal = false;
				ResetReloadTrackers();
				ResetLocalShotPrediction();
				if ( ply.IsLocalHuman && hadPrevWeapon )
				{
					SelectorShowUntil = ZConVars.FastSwitch ? Time.Now + 3.5f : Time.Now + 0.25f;
					MagCheckShowUntil = 0f;
					ZGModContent.PlayRandomMountedSound( ZGModAssets.ConfirmSpins, null, 0.35f, Game.Random.Float( 0.94f, 1.06f ) );
				}
			}
		}

		// Sync local Reload-held state for hold-R continuous shell-by-shell reloading (#207)
		if ( ply.IsLocalHuman )
		{
			if ( !Networking.IsHost )
			{
				if ( !ply.NetInputAttack1 )
					_localBurstRemaining = 0;
				if ( item is not null && def is { IsFirearm: true } && def.Id != "weapon_taser" )
				{
					SyncLocalPredictedRounds( def, item );
					if ( _localBurstRemaining > 0 )
					{
						if ( Time.Now >= _localPredictNextFireTime )
						{
							if ( TryPredictLocalFirearmShot( ply, def, item, out int bSeq, out var bEye, out var bPos, out var bDir, out bool bHasMuz, out bool bAim, out float bLean, out bool bCrouch, out float bViewTime, out bool bPredWorld ) )
							{
								_localBurstRemaining--;
								RequestFireShotRpc( bSeq, bEye, bPos, bDir, bHasMuz, bAim, bLean, bCrouch, bViewTime, bPredWorld );
								if ( _localBurstRemaining == 0 )
									_localPredictNextFireTime = MathF.Max( _localPredictNextFireTime, Time.Now + 0.2f );
							}
							else
							{
								_localBurstRemaining = 0;
							}
						}
					}
					else if ( ply.NetInputAttack1 && item.FireMode == ZFireMode.Auto )
					{
						if ( TryPredictLocalFirearmShot( ply, def, item, out int aSeq, out var aEye, out var aPos, out var aDir, out bool aHasMuz, out bool aAim, out float aLean, out bool aCrouch, out float aViewTime, out bool aPredWorld ) )
							RequestFireShotRpc( aSeq, aEye, aPos, aDir, aHasMuz, aAim, aLean, aCrouch, aViewTime, aPredWorld );
					}
				}
				else
				{
					_localBurstRemaining = 0;
				}
			}
			bool rHeld = !ZPlayer.AnyMenuOpen && ZKeybinds.Down( "Reload" );
			if ( rHeld != _lastLocalReloadHeld )
			{
				_lastLocalReloadHeld = rHeld;
				if ( Networking.IsHost ) _reloadHeld = rHeld;
				else SetReloadHeldRpc( rHeld );
			}
		}

		var inv = ply.Inventory;
		if ( inv.IsValid() && _wepModelGo.IsValid() && _usingMountedModel && def is { IsFirearm: true } )
		{
			string curO = inv.ActiveOpticId ?? "";
			string curB = inv.ActiveBarrelId ?? "";
			string curG = inv.ActiveGripId ?? "";
			string curL = inv.ActiveLaserId ?? "";
			bool attChanged = !_loadedAttValid
				|| _loadedAttOptic != curO || _loadedAttBarrel != curB
				|| _loadedAttGrip != curG || _loadedAttLaser != curL;
			bool missingSight = !_attSightGo.IsValid() && HasAttachmentModel( curO );
			if ( attChanged || (missingSight && Time.Now >= _nextAttRetryAt) )
			{
				if ( missingSight && !attChanged ) _nextAttRetryAt = Time.Now + 0.35f;
				RebuildAttachmentModels( inv );
			}
		}

		// RPG-7 rocket bodygroup sync (0=loaded, 1=empty; weapon_hg_rpg.lua:140-170)
		if ( _wepRenderer.IsValid() && def?.Id is "weapon_hg_rpg" or "weapon_hg_rebelrpg" && item is not null )
			_wepRenderer.SetBodyGroup( 1, item.Clip > 0 ? 0 : 1 );

		if ( _muzzleLight.IsValid() && _muzzleLight.Enabled && Time.Now >= _muzzleLightUntil )
			_muzzleLight.Enabled = false;

		// Continuous 2s..4s post-fire barrel & hot-suppressor gunsmoke wisp trail (shared.lua:1131-1168, #217)
		if ( !Application.IsDedicatedServer && _barrelSmokeUntil > Time.Now && Time.Now >= _nextBarrelSmokeAt && _wepModelGo.IsValid() )
		{
			_nextBarrelSmokeAt = Time.Now + 0.14f;
			if ( GetMuzzleTrace( ply, out var smPos, out var smAng ) )
			{
				bool hasSupBar = !string.IsNullOrEmpty( item?.BarrelId ) && item.BarrelId.Contains( "supressor", StringComparison.OrdinalIgnoreCase );
				if ( hasSupBar ) smPos += smAng.ToRotation().Forward * 10f;
				float remFrac = Math.Clamp( (_barrelSmokeUntil - Time.Now) / 2.5f, 0.25f, 1f );
				ZBloodSystem.SpawnBloodCloud( Scene, smPos, Vector3.Up * (10f + 4f * remFrac) + ZMath.VectorRand( -3f, 3f ), 5f + 3f * remFrac, 0.85f, inWater: false, isSmoke: true );
			}
		}

		// Client tracked fire-extinguisher loop handle (stops cleanly on LMB release / switch / disable; #434 #9)
		if ( !Application.IsDedicatedServer )
		{
			if ( IsExtinguisherSpraying && def?.Id == "weapon_hg_extinguisher" )
			{
				var extEye = ply.GetEyeTransform();
				_extLoopHandle = ZBallisticsAudioHub.EnsureClientLoop( _extLoopHandle,
					"mount://gmod/sound/fire_extinguisher/fire_extinguisger_startloop.wav.vsnd",
					ZSounds.SmokeHiss, extEye.Position + extEye.Forward * 24f, 0.55f, 1.05f, 1100f );
			}
			else if ( _extLoopHandle.IsValid() )
			{
				_extLoopHandle.Stop( 0.12f );
				_extLoopHandle = null;
			}
		}

		Server_OnUpdateHost( ply, def, item );
	}
	private Rotation GetModelRotOffset( Model mdl = null, ZWeaponDef def = null )
	{
		string mp = _curAsset?.Model ?? "";
		if ( mp.Contains( "c_akm_bw", StringComparison.OrdinalIgnoreCase ) && _anim.Bank is null )
			return new Angles( 10.78f, -39.24f, 38.50f ).ToRotation();
		var raw = _curAsset?.RotOffset ?? Angles.Zero;
		if ( raw != Angles.Zero ) return raw.ToRotation();
		def ??= Player?.Inventory?.ActiveDef;
		if ( def?.Category == ZWeaponCategory.Melee )
		{
			if ( mp.Contains( "w_hammer", StringComparison.OrdinalIgnoreCase ) )
				return Rotation.FromRoll( 90f );
			if ( mp.Contains( "cs_militia/axe", StringComparison.OrdinalIgnoreCase ) )
				return Rotation.FromRoll( -90f );
			if ( mp.Contains( "w_crowbar", StringComparison.OrdinalIgnoreCase ) )
				return Rotation.FromPitch( -72f );
			mdl ??= _wepRenderer?.Model;
			if ( mdl is not null )
			{
				var sz = ZGModContent.GetTightVertexBounds( mdl ).Size;
				if ( sz.y > sz.z * 1.4f && sz.y > sz.x * 1.4f )
					return Rotation.FromRoll( 90f );
				if ( sz.x > sz.z * 1.8f && sz.x > sz.y * 1.8f )
					return Rotation.FromPitch( -72f );
			}
		}
		return Rotation.Identity;
	}

	private void ComputeGunMetrics( Model mdl, float scale, ZWeaponDef def )
	{
		_hasAuthoredGrip = false;
		if ( mdl is null ) return;

		var rotOff = GetModelRotOffset( mdl, def );
		bool small = def?.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;
		bool computed = false;

		try
		{
			var verts = mdl.GetVertices();
			if ( verts is not null && verts.Length > 0 )
			{
				int step = Math.Max( 1, verts.Length / 2400 );
				var pts = new List<Vector3>( Math.Min( verts.Length, 2500 ) );
				var ys = new List<float>( Math.Min( verts.Length, 2500 ) );
				for ( int i = 0; i < verts.Length; i += step )
				{
					var rp = rotOff * (verts[i].Position * scale);
					pts.Add( rp );
					ys.Add( rp.y );
				}
				ys.Sort();
				float medY = ys[ys.Count / 2];
				float yTol = small ? 2.6f : 3.8f;

				var mins = new Vector3( float.MaxValue );
				var maxs = new Vector3( float.MinValue );
				int kept = 0;
				foreach ( var p in pts )
				{
					if ( MathF.Abs( p.y - medY ) > yTol ) continue;
					mins = Vector3.Min( mins, p );
					maxs = Vector3.Max( maxs, p );
					kept++;
				}
				if ( kept >= 10 )
				{
					_gunMins = mins;
					_gunMaxs = maxs;
					_gunCenter = new Vector3( (mins.x + maxs.x) * 0.5f, medY, (mins.z + maxs.z) * 0.5f );
					float len = MathF.Max( maxs.x - mins.x, 2f );

					var frontZ = new List<float>();
					var midZ = new List<float>();
					var hgZ = new List<float>();
					foreach ( var p in pts )
					{
						if ( MathF.Abs( p.y - medY ) > yTol ) continue;
						float u = (p.x - mins.x) / len;
						if ( u >= 0.86f ) frontZ.Add( p.z );
						if ( u >= 0.28f && u <= 0.62f ) midZ.Add( p.z );
						if ( u >= 0.56f && u <= 0.76f ) hgZ.Add( p.z );
					}
					frontZ.Sort(); midZ.Sort(); hgZ.Sort();
					_barrelZ = frontZ.Count > 0 ? frontZ[frontZ.Count / 2] : (mins.z + (maxs.z - mins.z) * 0.72f);
					_railZ = midZ.Count > 0 ? midZ[(int)((midZ.Count - 1) * 0.96f)] : maxs.z;
					_handguardBottomZ = hgZ.Count > 0 ? hgZ[(int)((hgZ.Count - 1) * 0.08f)] : (mins.z + (maxs.z - mins.z) * 0.45f);
					computed = true;
				}
			}
		}
		catch { }

		if ( !computed )
		{
			var b = mdl.Bounds;
			var mins = new Vector3( float.MaxValue );
			var maxs = new Vector3( float.MinValue );
			for ( int i = 0; i < 8; i++ )
			{
				var c = new Vector3( (i & 1) != 0 ? b.Maxs.x : b.Mins.x, (i & 2) != 0 ? b.Maxs.y : b.Mins.y, (i & 4) != 0 ? b.Maxs.z : b.Mins.z );
				var rc = rotOff * (c * scale);
				mins = Vector3.Min( mins, rc );
				maxs = Vector3.Max( maxs, rc );
			}
			_gunMins = mins;
			_gunMaxs = maxs;
			_gunCenter = (mins + maxs) * 0.5f;
			_barrelZ = mins.z + (maxs.z - mins.z) * 0.72f;
			_railZ = maxs.z;
			_handguardBottomZ = mins.z + (maxs.z - mins.z) * 0.45f;
		}

		// Detect whether a c_ weapon model has authentic authored ValveBiped hand grip poses (not symmetric A-pose!)
		var rh = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_R_Hand" );
		var lh = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_L_Hand" );
		if ( rh is not null && lh is not null )
		{
			var bind = ZValveBipedRetarget.GetBindModelSpace( mdl );
			if ( rh.Index < bind.Length && lh.Index < bind.Length )
			{
				var rPos = bind[rh.Index].Position;
				var lPos = bind[lh.Index].Position;
				float dy = MathF.Abs( rPos.y - lPos.y );
				float dx = MathF.Abs( rPos.x - lPos.x );
				float symY = MathF.Abs( rPos.y + lPos.y );
				bool isSymmetricAPose = dy > 13f && dx < 1.5f && symY < 5f;
				var rRot = rotOff * (rPos * scale);
				bool nearGun = rRot.Distance( _gunCenter ) < (small ? 14f : 26f);
				if ( !isSymmetricAPose && nearGun && dy < 12f )
				{
					_hasAuthoredGrip = true;
					_wepRhBind = bind[rh.Index];
					_wepLhBind = bind[lh.Index];
				}
			}
		}
	}

	private void RebuildWeaponModels( ZWeaponDef def, ZWeaponItem item, bool fromAsyncReady = false )
	{
		int myGen = ++_modelBuildGen;
		_attBuildGen++;
		_loadedModelWeaponId = def?.Id ?? "";
		_loadedAttValid = false;
		_loadedGModGen = ZGModContent.IndexGeneration;
		_nextModelRetryAt = Time.Now + 1.5f;
		_usingMountedModel = false;
		_isSubstitutedModel = false;
		_hasAuthoredGrip = false;
		_curAsset = def is not null ? ZGModContent.GetWeaponAsset( def.Id ) : null;
		_curExact = null;
		_rigExact = null;
		_usingExactFake = false;
		_usingExactReal = false;
		_usingExactWorld = false;
		_anim.Unbind();
		ResetWeaponTransformState( def?.Id ?? "" );
		if ( _wepModelGo.IsValid() ) _wepModelGo.Destroy();
		_wepModelGo = null;
		_wepRenderer = null;
		_muzzleLight = null;
		_attFlashlight = null;
		_attSightGo = _attBarrelGo = _attGripGo = _attLaserGo = null;
		DestroyExtraAttachments();
		RefreshOpticFovBounds();

		if ( def is null || def.Category == ZWeaponCategory.Hands || string.IsNullOrEmpty( def.WorldModel ) ) return;

		bool hasExact = ZWeaponExactData.TryGet( def.Id, out var wEx );
		if ( !Application.IsDedicatedServer )
		{
			if ( _curAsset is not null )
			{
				ZGModContent.PreloadSound( _curAsset.FireSound );
				ZGModContent.PreloadSound( _curAsset.SuppressedSound );
				ZGModContent.PreloadSound( _curAsset.ReloadSound );
			}
			if ( def.IsRevolver && def.Id != "weapon_osapb" )
			{
				PreloadRawSourceSound( "weapons/usp_match/usp_match_magout.wav" );
				PreloadRawSourceSound( "weapons/usp_match/usp_match_magin.wav" );
			}
			if ( hasExact && wEx is not null )
			{
				PreloadRawSourceSound( wEx.Sound?.Path );
				PreloadRawSourceSound( wEx.SoundFP?.Path );
				PreloadRawSourceSound( wEx.SuppressedSound?.Path );
				PreloadRawSourceSound( wEx.SuppressedSoundFP?.Path );
				PreloadRawSourceSound( wEx.SoundEmpty?.Path );
				PreloadRawSourceSound( wEx.DeploySnd?.Path );
				PreloadRawSourceSound( wEx.HolsterSnd?.Path );
				PreloadRawSourceSound( wEx.DistSound );
				PreloadRawSourceSound( wEx.ReloadSound );
				PreloadRawSourceSound( wEx.CockSound );
				PreloadRawSourceSound( wEx.AttackHit );
				PreloadRawSourceSound( wEx.AttackHitFlesh );
				PreloadRawSourceSound( wEx.Attack2Hit );
				PreloadRawSourceSound( wEx.Attack2HitFlesh );
				if ( wEx.FakeReloadSounds is not null )
					foreach ( var rs in wEx.FakeReloadSounds ) PreloadRawSourceSound( rs.Path );
				if ( wEx.FakeEmptyReloadSounds is not null )
					foreach ( var rs in wEx.FakeEmptyReloadSounds ) PreloadRawSourceSound( rs.Path );
				if ( wEx.ReloadSoundes is not null )
					foreach ( var rs in wEx.ReloadSoundes )
						if ( !string.IsNullOrEmpty( rs ) && !rs.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
							PreloadRawSourceSound( rs );
				if ( wEx.AnimsEvents is not null )
				{
					foreach ( var kv in wEx.AnimsEvents )
					{
						if ( kv.Value is null ) continue;
						foreach ( var ev in kv.Value )
						{
							if ( ev.Kind != "snd" || string.IsNullOrEmpty( ev.Arg ) ) continue;
							string a = ev.Arg;
							if ( a.EndsWith( "shell-insert-0", StringComparison.OrdinalIgnoreCase ) )
							{
								int maxV = a.Contains( "spas12", StringComparison.OrdinalIgnoreCase ) ? 9 : 3;
								for ( int vi = 1; vi <= maxV; vi++ ) PreloadRawSourceSound( $"{a}{vi}.ogg" );
							}
							else if ( a.EndsWith( "mosin_bullet_insert_", StringComparison.OrdinalIgnoreCase ) )
								for ( int vi = 1; vi <= 5; vi++ ) PreloadRawSourceSound( $"{a}{vi}.wav" );
							else if ( a.EndsWith( "mosin_bulletin_", StringComparison.OrdinalIgnoreCase ) )
								for ( int vi = 1; vi <= 4; vi++ ) PreloadRawSourceSound( $"{a}{vi}.wav" );
							else if ( a.EndsWith( "bullet_insert_0", StringComparison.OrdinalIgnoreCase ) )
								for ( int vi = 1; vi <= 3; vi++ ) PreloadRawSourceSound( $"{a}{vi}.wav" );
							else if ( a.EndsWith( "arrow_load_0", StringComparison.OrdinalIgnoreCase ) )
								for ( int vi = 1; vi <= 3; vi++ ) PreloadRawSourceSound( $"{a}{vi}.wav" );
							else if ( a.EndsWith( "arrow_fetch_0", StringComparison.OrdinalIgnoreCase ) || a.EndsWith( "bow_pullback_0", StringComparison.OrdinalIgnoreCase ) )
								for ( int vi = 1; vi <= 4; vi++ ) PreloadRawSourceSound( $"{a}{vi}.wav" );
							else
								PreloadRawSourceSound( a );
						}
					}
				}
				if ( !string.IsNullOrEmpty( wEx.CustomShell ) && ZShellExactData.TryGet( wEx.CustomShell, out var shPre ) && shPre.CustomSounds is not null )
					foreach ( var cs in shPre.CustomSounds ) PreloadRawSourceSound( cs );
			}
		}

		string mountPath = null;
		bool substituted = false;
		bool usedExactFake = false;
		bool usedExactReal = false;
		if ( hasExact && wEx is not null )
		{
			string pref = null;
			if ( !string.IsNullOrEmpty( wEx.WorldModelFake ) )
			{
				pref = wEx.WorldModelFake;
				usedExactFake = true;
			}
			else if ( !string.IsNullOrEmpty( wEx.WorldModelReal ) )
			{
				pref = wEx.WorldModelReal;
				usedExactReal = true;
			}
			if ( !string.IsNullOrEmpty( pref ) )
			{
				// Prefer the weapon's authentic bundled model (c_ur_ak.vmdl, c_ud_m16.vmdl, etc.);
				// only fall back to c_akm_bw / v_416c if the native bundled asset is somehow absent.
				mountPath = ZGModContent.ResolvePath( "mount://gmod/" + pref + ".vmdl" );
				if ( string.IsNullOrEmpty( mountPath ) )
				{
					if ( pref.EndsWith( "c_ur_ak.mdl", StringComparison.OrdinalIgnoreCase ) )
					{
						pref = "models/weapons/tfa_ins2/c_akm_bw.mdl";
						substituted = true;
						mountPath = ZGModContent.ResolvePath( "mount://gmod/" + pref + ".vmdl" );
					}
					else if ( pref.EndsWith( "c_ud_m16.mdl", StringComparison.OrdinalIgnoreCase ) )
					{
						pref = def.Id.Contains( "sr25", StringComparison.OrdinalIgnoreCase ) ? "models/weapons/zcity/c_sr25_eft.mdl" : "models/weapons/zcity/v_416c.mdl";
						substituted = true;
						mountPath = ZGModContent.ResolvePath( "mount://gmod/" + pref + ".vmdl" );
					}
				}
			}
		}
		_isSubstitutedModel = substituted;
		if ( string.IsNullOrEmpty( mountPath ) )
		{
			usedExactFake = false;
			usedExactReal = false;
			mountPath = ZGModContent.ResolveWeaponModelPath( def.Id );
		}
		_loadedResolvedPath = mountPath ?? "";
		float assetScale = _curAsset?.Scale > 0.05f ? _curAsset.Scale : 1f;

		float ComputeScale( Model m, bool mounted )
		{
			if ( !mounted ) return def.ModelScale;
			// Exact TPIK WorldModelFake / WorldModelReal rigs MUST stay at authored FakeScale / ModelScale2 so child WorldModelExchange never inflates 2.4-2.9x (#440 #1, #448, #452 #1)!
			if ( usedExactFake && wEx is not null ) return wEx.FakeScale > 0.01f ? wEx.FakeScale : assetScale;
			if ( usedExactReal && wEx is not null ) return wEx.ModelScale2 > 0.01f ? wEx.ModelScale2 : 1f;
			if ( def.IsFirearm ) return assetScale;
			var sz = m is not null ? ZGModContent.GetTightVertexBounds( m ).Size : Vector3.Zero;
			if ( sz.LengthSquared < 0.01f ) sz = m?.Bounds.Size ?? Vector3.Zero;
			float maxDim = Math.Max( sz.x, Math.Max( sz.y, sz.z ) );
			if ( maxDim <= 0.1f ) return 0.85f * assetScale;
			float target = def.Category == ZWeaponCategory.Melee ? (def.TwoHanded ? 30f : 14.5f) : 9.5f;
			return Math.Clamp( target / maxDim, 0.35f, 1.1f ) * assetScale;
		}

		// Create container & renderer BEFORE async load so callbacks never race or drop on fast switches (ABA-safe via _modelBuildGen)
		var targetGo = new GameObject( true, $"Wep_{def.Id}" ) { NetworkMode = NetworkMode.Never };
		targetGo.Tags.Add( "weapon" );
		if ( Player?.IsLocalHuman == true ) targetGo.Tags.Add( "localweapon" );
		var targetRenderer = targetGo.AddComponent<SkinnedModelRenderer>();
		targetRenderer.UseAnimGraph = false;
		targetRenderer.CreateAttachments = true;
		targetRenderer.RenderType = ModelRenderer.ShadowRenderType.On;
		_wepModelGo = targetGo;
		_wepRenderer = targetRenderer;

		bool asyncCompleted = false;
		var mdl = ZGModContent.GetModelOrFallback( mountPath, def.WorldModel, loaded =>
		{
			if ( !IsValid || _modelBuildGen != myGen ) return;
			asyncCompleted = true;
			if ( !fromAsyncReady )
			{
				// Destroy fallback GameObject/SkinnedModelRenderer & rebuild cleanly from warm ModelCache
				// so cold first-equip matches a fresh Hands -> Item equip bit-for-bit (#342)!
				var curDef = Player?.Inventory?.ActiveDef;
				var curItem = Player?.Inventory?.ActiveItem;
				if ( curDef is not null && curDef.Id == def.Id )
					RebuildWeaponModels( curDef, curItem, fromAsyncReady: true );
				return;
			}
			if ( !targetGo.IsValid() || !targetRenderer.IsValid() ) return;
			_usingMountedModel = true;
			targetRenderer.Model = loaded;
			targetRenderer.Tint = Color.White;
			float sc = ComputeScale( loaded, true );
			targetGo.WorldScale = sc;
			ZGModContent.ApplyWeaponVisuals( targetRenderer, _curAsset, applyBodyGroups: !substituted );
			BindWeaponAnimations( loaded, mountPath, def, Player?.Inventory?.ActiveItem ?? item );
			ComputeGunMetrics( loaded, sc, def );
			ResetWeaponTransformState( def.Id );
			if ( def.IsFirearm && Time.Now - _lastWeaponSwitchAt < 0.35f )
			{
				_deployStartTime = Time.Now;
				_seedDeployOffsetOnNextFrame = true;
			}
			_loadedAttValid = false;
			if ( def.IsFirearm && Player?.Inventory is { IsValid: true } invNow )
				RebuildAttachmentModels( invNow );
		}, out bool isMounted );

		if ( asyncCompleted ) return;
		if ( mdl is null && string.IsNullOrEmpty( mountPath ) )
		{
			targetGo.Destroy();
			_wepModelGo = null;
			_wepRenderer = null;
			return;
		}
		_usingMountedModel = isMounted;
		if ( mdl is not null )
		{
			targetRenderer.Model = mdl;
			targetRenderer.Tint = isMounted ? Color.White : def.Tint;
			float initScale = ComputeScale( mdl, isMounted );
			targetGo.WorldScale = initScale;
			if ( isMounted ) ZGModContent.ApplyWeaponVisuals( targetRenderer, _curAsset, applyBodyGroups: !substituted );
			if ( isMounted ) BindWeaponAnimations( mdl, mountPath, def, item );
			ComputeGunMetrics( mdl, initScale, def );
		}

		if ( def.IsFirearm && !Application.IsDedicatedServer )
		{
			var mlGo = new GameObject( true, "MuzzleLight" ) { Parent = targetGo };
			_muzzleLight = mlGo.AddComponent<PointLight>();
			_muzzleLight.Radius = 320f;
			_muzzleLight.LightColor = new Color( 1.0f, 0.94f, 0.67f ) * 3.8f;
			_muzzleLight.Shadows = false;
			_muzzleLight.Enabled = false;
		}
		if ( isMounted && def.IsFirearm && Player?.Inventory is { IsValid: true } invReady )
			RebuildAttachmentModels( invReady );
	}

	private static bool HasAttachmentModel( string attId )
	{
		if ( string.IsNullOrEmpty( attId ) ) return false;
		var def = ZGModCatalog.GetAttachment( attId );
		if ( !string.IsNullOrEmpty( def?.Model ) ) return true;
		return ZAttachmentExactData.TryGet( attId, out var ex ) && !string.IsNullOrEmpty( ex.Model );
	}

	private void RebuildAttachmentModels( ZInventory inv )
	{
		int myAttGen = ++_attBuildGen;
		string oId = inv.ActiveOpticId ?? "";
		string bId = inv.ActiveBarrelId ?? "";
		string gId = inv.ActiveGripId ?? "";
		string lId = inv.ActiveLaserId ?? "";

		if ( _attSightGo.IsValid() ) _attSightGo.Destroy();
		if ( _attBarrelGo.IsValid() ) _attBarrelGo.Destroy();
		if ( _attGripGo.IsValid() ) _attGripGo.Destroy();
		if ( _attLaserGo.IsValid() ) _attLaserGo.Destroy();
		_attSightGo = _attBarrelGo = _attGripGo = _attLaserGo = null;
		DestroyExtraAttachments();
		_attFlashlight = null;
		if ( string.IsNullOrEmpty( bId ) ) _suppressorHeat = 0f;
		RefreshOpticFovBounds();
		if ( !_wepModelGo.IsValid() || !_usingMountedModel )
		{
			_loadedAttValid = false;
			return;
		}
		_loadedAttValid = true;
		_loadedAttOptic = oId ?? "";
		_loadedAttBarrel = bId ?? "";
		_loadedAttGrip = gId ?? "";
		_loadedAttLaser = lId ?? "";

		GameObject SpawnAtt( string name, string attId, out ZAttachmentDef def, out ZAttachmentExact attEx )
		{
			def = ZGModCatalog.GetAttachment( attId );
			ZAttachmentExactData.TryGet( attId, out attEx );
			if ( def is null && attEx is null ) return null;
			string rawModel = def?.Model ?? (!string.IsNullOrEmpty( attEx?.Model ) ? "mount://gmod/" + attEx.Model.TrimStart( '/' ) + ".vmdl" : null);
			if ( string.IsNullOrEmpty( rawModel ) ) return null;
			string mp = ZGModContent.ResolvePath( rawModel );
			if ( string.IsNullOrEmpty( mp ) ) return null;
			var go = new GameObject( true, name ) { Parent = _wepModelGo, NetworkMode = NetworkMode.Never };
			go.Tags.Add( "weapon" );
			if ( Player?.IsLocalHuman == true ) go.Tags.Add( "localweapon" );
			ModelRenderer mr;
			if ( attEx?.Bonemerge == true && _wepRenderer.IsValid() )
			{
				var smr = go.AddComponent<SkinnedModelRenderer>();
				smr.UseAnimGraph = false;
				smr.BoneMergeTarget = _wepRenderer;
				mr = smr;
			}
			else
			{
				mr = go.AddComponent<ModelRenderer>();
			}
			mr.RenderType = ModelRenderer.ShadowRenderType.On;
			bool attAsyncDone = false;
			var mdl = ZGModContent.GetModelOrFallback( mp, null, l =>
			{
				if ( !IsValid || _attBuildGen != myAttGen || !mr.IsValid() ) return;
				attAsyncDone = true;
				mr.Model = l;
				ZGModContent.FixAttachmentMaterials( mr );
				OnAttachmentModelLoaded( name, attId, mr );
			}, out bool ok );
			if ( !attAsyncDone && ok && mdl is not null ) { mr.Model = mdl; ZGModContent.FixAttachmentMaterials( mr ); OnAttachmentModelLoaded( name, attId, mr ); }
			return go;
		}

		_attSightGo = SpawnAtt( "Att_Sight", oId, out _, out _ );
		_attBarrelGo = SpawnAtt( "Att_Barrel", bId, out _, out _ );
		_attGripGo = SpawnAtt( "Att_Grip", gId, out _, out _ );
		_attLaserGo = SpawnAtt( "Att_Laser", lId, out var lDef, out var lEx );
		if ( HasAttachmentModel( oId ) && !_attSightGo.IsValid() )
			_nextAttRetryAt = Time.Now + 0.35f;
		RebuildAutoMountAndDualSight( oId );
		bool hasFlash = lDef is { HasFlashlight: true } || lEx is { SupportFlashlight: true };
		bool isIr = lDef is { IsIrFlashlight: true } || lEx is { NvgFlashlight: true };
		if ( _attLaserGo.IsValid() && hasFlash && !Application.IsDedicatedServer )
		{
			_attFlashlight = _attLaserGo.AddComponent<SpotLight>();
			_attFlashlight.Radius = isIr ? 1800f : 1100f;
			_attFlashlight.ConeInner = 18f;
			_attFlashlight.ConeOuter = 40f;
			_attFlashlight.Shadows = false;
			_attFlashlight.LightColor = isIr ? new Color( 0.45f, 1f, 0.55f ) * 2.8f : new Color( 1f, 0.96f, 0.88f ) * 2.2f;
			_attFlashlight.Enabled = false;
		}
	}

	private static (Rotation Rot, Vector3 PivotLocal) ComputeAttachmentBasis( Model mdl, string mode )
	{
		if ( mdl is null ) return (Rotation.Identity, Vector3.Zero);
		var b = ZGModContent.GetTightVertexBounds( mdl );
		var sz = b.Size;
		Rotation r = Rotation.Identity;
		if ( mode is "barrel" or "sight" or "laser" && sz.y > sz.x * 1.4f )
			r = Rotation.FromYaw( -90f );
		else if ( mode == "laser_side" )
		{
			if ( sz.y > sz.x * 1.4f ) r = Rotation.FromYaw( -90f );
			r = Rotation.FromRoll( 90f ) * r;
		}
		var rMin = new Vector3( float.MaxValue );
		var rMax = new Vector3( float.MinValue );
		for ( int i = 0; i < 8; i++ )
		{
			var c = new Vector3( (i & 1) != 0 ? b.Maxs.x : b.Mins.x, (i & 2) != 0 ? b.Maxs.y : b.Mins.y, (i & 4) != 0 ? b.Maxs.z : b.Mins.z );
			var rc = r * c;
			rMin = Vector3.Min( rMin, rc );
			rMax = Vector3.Max( rMax, rc );
		}
		var rcMid = (rMin + rMax) * 0.5f;
		Vector3 pivot = mode switch
		{
			"barrel" => new Vector3( rMin.x, rcMid.y, rcMid.z ),
			"sight" => new Vector3( rcMid.x, rcMid.y, rMin.z ),
			"dovetail" => new Vector3( rcMid.x, rMax.y, rMin.z + (rMax.z - rMin.z) * 0.45f ),
			"grip" => new Vector3( rcMid.x, rcMid.y, rMax.z ),
			"laser" => new Vector3( rcMid.x, rcMid.y, rMin.z ),
			"laser_side" => new Vector3( rcMid.x, rMax.y, rcMid.z ),
			_ => rcMid
		};
		return (r, pivot);
	}

	private void AlignAttachments( Transform aimTx, ZWeaponDef def, bool scopedOverlay )
	{
		float len = MathF.Max( _gunMaxs.x - _gunMins.x, 4f );
		bool small = def?.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;

		void Place( GameObject go, string attId, Vector3 mountLocal, string mode )
		{
			if ( !go.IsValid() ) return;
			var mr = go.GetComponent<ModelRenderer>();
			go.Enabled = !scopedOverlay && mr.IsValid() && mr.Model is not null;
			if ( !go.Enabled ) return;
			var att = ZGModCatalog.GetAttachment( attId );
			float sc = att?.Scale ?? 1f;
			var (localRot, pivotInGunFrame) = ComputeAttachmentBasis( mr.Model, mode );
			go.WorldRotation = aimTx.Rotation * localRot;
			go.WorldPosition = aimTx.PointToWorld( mountLocal - pivotInGunFrame * sc );
			go.WorldScale = sc;
		}

		var sightDef = ZGModCatalog.GetAttachment( Player?.Inventory?.ActiveOpticId );
		bool dove = sightDef?.MountType == "dovetail";
		var sightMount = dove
			? new Vector3( _gunMins.x + len * 0.40f, _gunCenter.y + 0.95f, _railZ - 1.05f )
			: new Vector3( _gunMins.x + len * (small ? 0.36f : 0.44f), _gunCenter.y, _railZ - 0.08f );
		Place( _attSightGo, Player?.Inventory?.ActiveOpticId, sightMount, dove ? "dovetail" : "sight" );

		var muzMount = new Vector3( _gunMaxs.x - 0.35f, _gunCenter.y, _barrelZ );
		Place( _attBarrelGo, Player?.Inventory?.ActiveBarrelId, muzMount, "barrel" );

		var gripMount = new Vector3( _gunMins.x + len * 0.72f, _gunCenter.y, _handguardBottomZ + 0.12f );
		Place( _attGripGo, Player?.Inventory?.ActiveGripId, gripMount, "grip" );

		var laserMount = small
			? new Vector3( _gunMins.x + len * 0.72f, _gunCenter.y, _handguardBottomZ )
			: new Vector3( _gunMins.x + len * 0.74f, _gunCenter.y - 1.15f, _barrelZ );
		Place( _attLaserGo, Player?.Inventory?.ActiveLaserId, laserMount, small ? "grip" : "laser_side" );
	}

	// UpdateWeaponTransform moved to ZWeaponController.Transform.cs

	private bool IsManualCycle( ZWeaponDef def )
	{
		if ( def is null ) return false;
		// Single-shot muzzle-loaders / breech-loaders / bows reload directly instead of fake empty bolt-cycling (#445 #1)
		if ( def.Id is "weapon_musket" or "weapon_ptrd" or "weapon_flintlock" or "weapon_hg_crossbow" or "weapon_hg_bow" )
			return false;
		if ( def.BoltAction ) return true;
		var ex = _curExact ?? (ZWeaponExactData.TryGet( def.Id, out var e ) ? e : null);
		return ex is { AutomaticDraw: false };
	}

	private bool CanFireFirearmNow( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool faked )
	{
		if ( ZGameManager.Current?.IsAttackLocked == true ) return false;
		if ( ply.Organism.Handcuffed ) return false;
		if ( ply.Organism.RArmAmputated && def.TwoHanded ) return false;
		if ( faked && (!def.WorkWithFake || !IsFakeWeaponInUse( ply )) ) return false;
		if ( ply.NetInputUse && !faked ) return false;
		if ( IsWeaponSprinting( ply ) || IsReloading || ShootgunReloadUntil > Time.Now || Time.Now < DeployUntil ) return false;
		return true;
	}

	private float GetDamageMultiplier( string id )
	{
		if ( _curExact?.DamageMultiplier > 0.01f ) return _curExact.DamageMultiplier;
		return id == "weapon_combinesniper" ? 3f : 1f;
	}
	private float GetPenetrationMultiplier( string id )
	{
		if ( _curExact?.PenetrationMultiplier > 0.01f ) return _curExact.PenetrationMultiplier;
		return id switch
		{
			"weapon_combinesniper" => 4f,
			"weapon_winchester" => 2f,
			_ => 1f
		};
	}
	private static bool IsIntegrallySuppressed( string id ) => id is "weapon_asval" or "weapon_tranquilizer";
	private static string GetSecShellKey( string id ) => id switch
	{
		"weapon_hk21" => "mc51len",
		"weapon_m249" => "m249len",
		"weapon_m60" or "weapon_pkm" => "m60len",
		_ => null
	};

	private static float GetCaliberMuzzleScale( ZWeaponDef def, ZAmmoDef ammo, bool suppressed )
	{
		if ( suppressed ) return 0.15f;
		if ( def is null ) return 0.6f;
		if ( def.Id is "weapon_ptrd" or "weapon_ptrd_fun_auto" or "weapon_kord" or "weapon_m98b" ) return 1.15f;
		if ( def.Category == ZWeaponCategory.Shotgun ) return 0.85f;
		if ( def.Category is ZWeaponCategory.Sniper or ZWeaponCategory.LMG ) return 0.85f;
		if ( def.Category is ZWeaponCategory.Rifle or ZWeaponCategory.Carbine ) return 0.72f;
		if ( def.Category == ZWeaponCategory.SMG ) return 0.50f;
		if ( ammo?.DiameterMm > 0f && ammo.DiameterMm <= 6f ) return 0.38f;
		return 0.48f;
	}

	private bool HasTimedReloadSounds()
	{
		var rig = _rigExact ?? _curExact;
		if ( rig is null ) return false;
		if ( _usingExactFake )
		{
			var snds = ReloadWasEmpty && rig.FakeEmptyReloadSounds is { Length: > 0 } ? rig.FakeEmptyReloadSounds : rig.FakeReloadSounds;
			if ( snds is { Length: > 0 } ) return true;
		}
		return rig.ReloadSoundes is { Length: > 0 };
	}

	private bool HasAnimEventSounds( string seqKey ) => HasAnimEventKind( seqKey, "snd" );

	private bool HasAnimEventKind( string seqKey, string kind )
	{
		var rig = _rigExact ?? _curExact;
		if ( rig?.AnimsEvents is null || rig.AnimsEvents.Count == 0 ) return false;
		string resolved = null;
		rig.AnimList?.TryGetValue( seqKey, out resolved );
		foreach ( var kv in rig.AnimsEvents )
		{
			if ( kv.Value is null || kv.Value.Length == 0 ) continue;
			bool match = kv.Key.Equals( seqKey, StringComparison.OrdinalIgnoreCase )
				|| (!string.IsNullOrEmpty( resolved ) && kv.Key.Equals( resolved, StringComparison.OrdinalIgnoreCase ));
			if ( !match ) continue;
			foreach ( var ev in kv.Value )
			{
				if ( ev.Kind != kind ) continue;
				if ( kind != "snd" || !string.IsNullOrEmpty( ev.Arg ) ) return true;
			}
		}
		return false;
	}

	[Rpc.Broadcast]
	private void BroadcastExtinguisherSprayFxRpc( Vector3 pos, Vector3 dir )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var vel = dir.Normal * 145f + Vector3.Up * 10f + ZMath.VectorRand( -18f, 18f );
		ZBloodSystem.SpawnBloodCloud( Scene, pos, vel, 12f, 0.55f, inWater: false, isSmoke: true );
	}

	private void PlayDryFireSound( ZPlayer ply, ZWeaponDef def )
	{
		var pos = ply.GetEyeTransform().Position;
		if ( _curExact?.SoundEmpty is { } se && !string.IsNullOrEmpty( se.Path ) )
		{
			float p = se.PitchMin > 1f ? Game.Random.Float( se.PitchMin, MathF.Max( se.PitchMin, se.PitchMax ) ) * 0.01f : 1f;
			BroadcastRawSoundRpc( se.Path, pos, 0.7f, p );
		}
		else
		{
			BroadcastSound3DRpc( def?.IsRevolver == true ? ZSounds.RevolverDry : ZSounds.DryFire, pos, 0.7f, 1f );
		}
	}

	[Rpc.Broadcast]
	private void BroadcastRawSoundRpc( string rawPath, Vector3 pos, float volume, float pitch )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( rawPath ) ) return;
		if ( !ZGModContent.TryPlaySoundScript( rawPath, pos, volume, pitch ) )
			PlayRawSourceSound( rawPath, pos, volume, pitch );
	}

	[Rpc.Broadcast]
	private void BroadcastSound3DRpc( string soundEvent, Vector3 pos, float volume, float pitch )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( soundEvent ) ) return;
		ZMath.PlaySound3D( soundEvent, pos, volume, pitch );
	}

	private void TriggerMuzzleFlashLocal( Vector3 pos, Vector3 dir, bool suppressed, float flashScale )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		if ( _muzzleLight.IsValid() )
		{
			_muzzleLight.WorldPosition = pos;
			_muzzleLight.Radius = suppressed ? 20f : Game.Random.Float( 60f, 75f );
			_muzzleLight.LightColor = new Color(
				Game.Random.Float( 245f, 255f ) / 255f,
				Game.Random.Float( 245f, 255f ) / 255f,
				Game.Random.Float( 150f, 200f ) / 255f ) * Game.Random.Float( 7f, 8f );
			_muzzleLight.Enabled = true;
			_muzzleLightUntil = Time.Now + 0.02f;
		}

		// Spawn FxMuzzleFlash ONLY on unsuppressed shots (prefab has Brightness=200 orange flame; #217, #451 #11)
		if ( !suppressed )
		{
			var prefab = ResourceLibrary.Get<PrefabFile>( ZModels.FxMuzzleFlash );
			if ( prefab is not null )
			{
				var go = GameObject.Clone( prefab, new CloneConfig
				{
					Transform = new Transform( pos, ZBallistics.SafeLookAt( dir ), Math.Clamp( flashScale, 0.1f, 2f ) ),
					StartEnabled = false
				} );
				if ( go.IsValid() )
				{
					go.NetworkMode = NetworkMode.Never;
					go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
					go.Tags.Add( "effect" );
					foreach ( var comp in go.GetComponentsInChildren<Component>( true ) )
					{
						if ( comp.IsValid() && comp.GetType().Name.Contains( "Light", StringComparison.OrdinalIgnoreCase ) )
							comp.Enabled = false;
					}
					var life = go.AddComponent<ZAutoDestroy>();
					life.Lifetime = 0.12f;
					go.Enabled = true;
				}
			}
		}

		// Kick off lingering 2s..4s barrel & suppressor gunsmoke wisp trail (shared.lua:1131-1168, #217, #451 #11)
		_barrelSmokeUntil = Time.Now + Math.Clamp( 2.0f + _suppressorHeat * 0.12f, 2.0f, 4.0f );
		_nextBarrelSmokeAt = Time.Now + 0.08f;
		if ( !suppressed )
			ZBloodSystem.SpawnBloodCloud( Scene, pos, Vector3.Up * 12f + ZMath.VectorRand( -6f, 6f ), 8f, 1.1f, inWater: false, isSmoke: true );
		else
			ZBloodSystem.SpawnBloodCloud( Scene, pos, dir.Normal * 28f + Vector3.Up * 8f + ZMath.VectorRand( -3f, 3f ), 4.5f, 0.75f, inWater: false, isSmoke: true );
	}

	// Consolidated shot FX broadcast: one RPC per shot replaces separate EmitShoot + MuzzleFx + ShootVisual channels.
	// shotSeq > 0 confirms the shooter's locally predicted click shot so duplicate effects are skipped exactly;
	// shotSeq == 0 covers host/bot/auto-fire shots via the bounded auto-prediction counter.
	[Rpc.Broadcast]
	private void BroadcastShotFxRpc( int shotSeq, string weaponId, bool suppressed, Vector3 pos, Vector3 dir, Vector3 right, float force, int pellets, string fallbackSound, string ammoType, bool isShotgun, bool noShell, float flashScale )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( shotSeq > 0 )
		{
			if ( _predictedShotFxSeqs.Remove( shotSeq ) ) return;
		}
		else if ( TryConsumePredictedSuppression( ref _suppressServerAutoFxCount ) ) return;

		if ( !Networking.IsHost )
		{
			_suppressorHeat = MathF.Min( _suppressorHeat + 0.2f, 60f );
			_lastShotTime = Time.Now;
		}
		ZGModContent.PlayWeaponFireLayered( Scene, weaponId, suppressed, pos, force, pellets, fallbackSound );
		TriggerMuzzleFlashLocal( pos, dir, suppressed, flashScale );

		var ply = Player;
		if ( ply.IsValid() )
		{
			ply.Retarget?.TriggerShootFlinch( force, pellets );
			if ( !ply.IsLocalHuman )
			{
				_lastShootRealTime = Time.Now;
				_lastForce = force;
				_lastNumBullet = Math.Max( 1, pellets );
				_shootAnimVal = _curExact?.ShootAnimMul > 0.05f ? _curExact.ShootAnimMul : 2f;
			}
			PlayWeaponAnimKeyLocal( "fire", 0f, false, false, 0.01f );
		}

		if ( Networking.IsHost ) return;
		if ( !noShell )
		{
			var def = ply?.Inventory?.ActiveDef;
			if ( ply.IsValid() && def is not null && _wepRenderer.IsValid() )
			{
				EjectShellFromWeapon( ply, def, right, ammoType );
				string secLink = GetSecShellKey( def.Id );
				if ( !string.IsNullOrEmpty( secLink ) )
					EjectShellFromWeapon( ply, def, right * 0.85f + Vector3.Down * 0.2f, secLink, 0.75f );
			}
			else
			{
				SpawnShellCasing( pos - right * 2f, right, Rotation.Random, ammoType, isShotgun );
			}
		}
	}

	[Rpc.Broadcast]
	private void BroadcastEjectShellRpc( string shellKey, bool isShotgun, float speedMul )
	{
		if ( Networking.IsHost || Application.IsDedicatedServer ) return;
		var ply = Player;
		var def = ply?.Inventory?.ActiveDef;
		if ( ply.IsValid() && def is not null )
			EjectShellFromWeapon( ply, def, ply.GetEyeTransform().Right, shellKey, speedMul );
	}

	private void EjectShellFromWeapon( ZPlayer ply, ZWeaponDef def, Vector3 fallbackRight, string overrideKey = null, float speedMul = 1f )
	{
		// Suppress timed AnimEvents "shell" callbacks on toz106 post-dry cycle & mosin live-round start (#453 #3; host-clock only)
		if ( Networking.IsHost && overrideKey is null && Time.Now < SuppressAnimShellUntil ) return;
		string ejName = !string.IsNullOrEmpty( _rigExact?.FakeEjectBrassATT ) ? _rigExact.FakeEjectBrassATT : "ejectbrass";
		var ejAtt = _wepRenderer.IsValid() ? (_wepRenderer.GetAttachment( ejName, true ) ?? _wepRenderer.GetAttachment( "shell", true ) ?? _wepRenderer.GetAttachment( "eject", true ) ?? _wepRenderer.GetAttachment( "2", true )) : null;
		var eye = ply.GetEyeTransform();
		Vector3 ejectPos = ejAtt?.Position ?? (_wepModelGo.IsValid() ? _wepModelGo.WorldPosition : eye.Position + eye.Forward * 14f + fallbackRight * 4f - eye.Up * 3f);
		Angles ejectAng = ejAtt.HasValue ? ejAtt.Value.Rotation.Angles() : (_wepModelGo.IsValid() ? _wepModelGo.WorldRotation.Angles() : eye.Rotation.Angles());
		bool hasCustomAng = false;
		if ( _rigExact is not null )
		{
			if ( _rigExact.EjectPos != Vector3.Zero && _wepModelGo.IsValid() )
			{
				var r = ejectAng.ToRotation();
				ejectPos = _wepModelGo.WorldPosition + r.Right * _rigExact.EjectPos.x + r.Up * _rigExact.EjectPos.z + r.Forward * _rigExact.EjectPos.y;
			}
			if ( _rigExact.EjectAng != Angles.Zero )
			{
				(_, ejectAng) = ZMath.LocalToWorld( Vector3.Zero, _rigExact.EjectAng, Vector3.Zero, ejectAng );
				hasCustomAng = true;
			}
		}
		var ejectDir = (ejAtt.HasValue || hasCustomAng) ? ejectAng.ToRotation().Forward : fallbackRight;
		GetMuzzleTrace( ply, out _, out var shellAng );
		if ( _rigExact is not null && _rigExact.CustomEjectAngle != Angles.Zero )
			(_, shellAng) = ZMath.LocalToWorld( Vector3.Zero, _rigExact.CustomEjectAngle, Vector3.Zero, shellAng );
		string shellKey = !string.IsNullOrEmpty( overrideKey ) ? overrideKey : (!string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : def.AmmoType);
		SpawnShellCasing( ejectPos, ejectDir * speedMul, shellAng.ToRotation(), shellKey, def.Category == ZWeaponCategory.Shotgun );
	}

	private static string NormalizeShellKey( string ammoType )
	{
		if ( string.IsNullOrEmpty( ammoType ) ) return "";
		var s = ammoType.ToLowerInvariant();
		if ( s.Contains( "5.56" ) ) return "556x45";
		if ( s.Contains( "5.45" ) ) return "545x39";
		if ( s.Contains( "7.62x39" ) ) return "762x39";
		if ( s.Contains( "7.62x51" ) ) return "762x51";
		if ( s.Contains( "7.62x54" ) ) return "762x54";
		if ( s.Contains( "366" ) ) return "366tkm";
		if ( s.Contains( "338" ) ) return ".338Lapua";
		if ( s.Contains( "12/70" ) && s.Contains( "slug" ) ) return "12x70slug";
		if ( s.Contains( "12/70" ) && s.Contains( "beanbag" ) ) return "12x70beanbag";
		if ( s.Contains( "12/70" ) ) return "12x70";
		if ( s.Contains( "20/70" ) ) return "20/70";
		if ( s.Contains( "9x19" ) ) return "9x19";
		if ( s.Contains( "9x18" ) ) return "9x18";
		if ( s.Contains( "45" ) ) return "45acp";
		if ( s.Contains( "50 action" ) ) return "50ae";
		if ( s.Contains( "12.7" ) || s.Contains( "14.5" ) ) return "50cal";
		if ( s.Contains( "22 long" ) ) return ".22lr";
		return ammoType;
	}

	private void SpawnShellCasing( Vector3 pos, Vector3 ejectVec, Rotation ejectRot, string ammoType, bool isShotgun )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var cam = Scene.Camera;
		if ( cam.IsValid() && cam.WorldPosition.DistanceSquared( pos ) > 512f * 512f ) return;
		if ( !ZShellExactData.TryGet( ammoType, out var shSpec ) )
			ZShellExactData.TryGet( NormalizeShellKey( ammoType ), out shSpec );
		string path = shSpec is not null
			? ZGModContent.ResolvePath( "mount://gmod/" + shSpec.Model + ".vmdl" )
			: ZGModContent.ResolvePath( ZGModContent.GetShellModelForAmmo( ammoType ) );
		if ( string.IsNullOrEmpty( path ) )
			path = ZGModContent.ResolvePath( ZGModContent.GetShellModelForAmmo( ammoType ) );
		if ( string.IsNullOrEmpty( path ) )
		{
			ZBloodSystem.SpawnPrefabFx( Scene, ZModels.FxBrassEject, pos, ejectRot, 1.5f, 1f );
			return;
		}

		// Prune any invalid casings so ActiveShells.Count always reflects live casings
		ActiveShells.RemoveAll( g => !g.IsValid() );

		var go = new GameObject( true, "ZShellCasing" ) { NetworkMode = NetworkMode.Never };
		if ( shSpec is not null && shSpec.Scale > 0.05f ) go.WorldScale = shSpec.Scale;
		go.Tags.Add( "effect" );
		go.Tags.Add( "debris" );
		go.WorldPosition = pos;
		go.WorldRotation = ejectRot;
		var mr = go.AddComponent<ModelRenderer>();
		mr.RenderType = ModelRenderer.ShadowRenderType.Off;
		var mdl = ZGModContent.GetModelOrFallback( path, null, l =>
		{
			if ( mr.IsValid() )
			{
				mr.Model = l;
				ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
			}
		}, out bool ok );
		if ( ok && mdl is not null )
		{
			mr.Model = mdl;
			ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
		}
		// Exact cl_shells.lua:83-96 box physics & axial tumble (realistic 0.03kg casing mass; #451 #12)
		var col = go.AddComponent<BoxCollider>();
		col.Scale = (shSpec?.PhysHalfExtents is { LengthSquared: > 0.001f } he ? he : new Vector3( 0.5f, 0.15f, 0.5f )) * 2f;
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 0.03f;
		var ownerVel = Player?.GetVelocity() ?? Vector3.Zero;
		rb.Velocity = ejectVec * 105f + ZMath.VectorRand( -5f, 5f ) + ownerVel / 1.1f;
		rb.AngularVelocity = (ZMath.VectorRand( -100f, 100f ) - ejectRot.Forward * Game.Random.Float( 1500f, 3500f )) * (MathF.PI / 180f);
		var sc = go.AddComponent<ZShellCasing>();
		sc.IsShotgun = isShotgun || string.Equals( shSpec?.SoundGroup, "12Guage", StringComparison.OrdinalIgnoreCase );
		sc.CustomSounds = shSpec?.CustomSounds;
		var life = go.AddComponent<ZAutoDestroy>();
		life.Lifetime = 10f;
		// Subtle hot-casing smoke trail puff (cl_shells.lua smoke_trail_wild)
		if ( ActiveShells.Count < 8 )
			ZBloodSystem.SpawnBloodCloud( Scene, pos, Vector3.Up * 14f + ejectVec * 8f, 6f, 0.7f, inWater: false, isSmoke: true );
		ActiveShells.Add( go );
		while ( ActiveShells.Count > MaxShells )
		{
			var old = ActiveShells[0];
			ActiveShells.RemoveAt( 0 );
			if ( old.IsValid() ) old.Destroy();
		}
	}

	[Rpc.Owner]
	private void ShowMagCheckRpc( string phrase, int bars, int spare ) => ShowMagCheckLocal( phrase, bars, spare );

	private static void ShowMagCheckLocal( string phrase, int bars, int spare )
	{
		MagCheckText = phrase;
		MagCheckBars = bars;
		MagCheckSpareMags = spare;
		MagCheckShowUntil = Time.Now + 4.5f;
	}

}

public sealed class ZShellCasing : Component, Component.ICollisionListener
{
	public bool IsShotgun { get; set; }
	public string[] CustomSounds { get; set; }
	private float _nextBounce;

	protected override void OnDestroy()
	{
		ZWeaponController.UnregisterShell( GameObject );
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( Time.Now < _nextBounce ) return;
		if ( MathF.Abs( collision.Contact.NormalSpeed ) < 50f ) return;
		_nextBounce = Time.Now + 0.12f;
		var pt = collision.Contact.Point;

		if ( CustomSounds is { Length: > 0 } cs )
		{
			string pick = Game.Random.FromArray( cs );
			if ( !string.IsNullOrEmpty( pick ) && ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{pick}.vsnd", pt, 0.34f, Game.Random.Float( 0.96f, 1.04f ), 650f ) )
				return;
		}

		// Exact cl_shells.lua 10-surface + water + indoor _int_ mapping (#182)
		string sn = collision.Other.Surface?.ResourceName?.ToLowerInvariant() ?? "";
		bool inWater = ZBlastUtil.IsPositionInWater( Scene, pt ) || sn.Contains( "water" ) || sn.Contains( "slosh" );
		string kind = inWater ? "water"
			: sn.Contains( "gravel" ) ? "gravel"
			: sn.Contains( "leaf" ) || sn.Contains( "leaves" ) || sn.Contains( "foliage" ) ? "leaves"
			: sn.Contains( "grass" ) ? "grass"
			: sn.Contains( "sand" ) ? "sand"
			: sn.Contains( "dirt" ) || sn.Contains( "mud" ) || sn.Contains( "soil" ) ? "dirt"
			: sn.Contains( "carpet" ) || sn.Contains( "cloth" ) || sn.Contains( "rubber" ) || sn.Contains( "flesh" ) ? "carpet"
			: sn.Contains( "metal" ) || sn.Contains( "vent" ) || sn.Contains( "grate" ) || sn.Contains( "chainlink" ) ? "metal"
			: sn.Contains( "wood" ) ? "wood"
			: "default";

		bool isIndoor = !inWater && Scene.Trace.Ray( pt + Vector3.Up * 2f, pt + Vector3.Up * 380f )
			.WithoutTags( "effect", "debris", "trigger", "player", "ragdoll", "pickup" ).Run().Hit;

		string prefix = IsShotgun ? "shell_12ga" : "shell_39mm";
		int rnd = Game.Random.Int( 1, 5 );
		float pitch = Game.Random.Float( 0.96f, 1.04f );

		if ( isIndoor && ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/zcity/shells/{prefix}_{kind}_int_{rnd}.mp3.vsnd", pt, 0.34f, pitch, 650f ) )
			return;
		if ( ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/zcity/shells/{prefix}_{kind}_{rnd}.mp3.vsnd", pt, 0.34f, pitch, 650f ) )
			return;
		if ( kind == "default" && ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/zcity/shells/{prefix}_dirt_{rnd}.mp3.vsnd", pt, 0.34f, pitch, 650f ) )
			return;

		var pool = IsShotgun ? ZGModAssets.ShellShotgunSfx : ZGModAssets.ShellRifleSfx;
		ZGModContent.PlayRandomMountedSound( pool, pt, 0.28f, Game.Random.Float( 0.92f, 1.1f ), 650f );
	}
}

namespace ZCity;

public sealed partial class ZWeaponController
{
	private void SetPinnedCarryState( bool pinned )
	{
		_grabPinned = pinned;
		SyncedHasPinnedCarry = pinned && _grabbedBody.IsValid();
	}

	private void Server_SetReloadHeld( bool held ) { _reloadHeld = held; }
	public void DropArmedGrenade( ZPlayer ply )
	{
		if ( !Networking.IsHost || !ply.IsValid() ) return;
		if ( GrenadeReady || IsCookingGrenade )
			ThrowCookedGrenade( ply, 0f );
		else if ( GrenadePinReadyAt > 0f )
			ResetGrenadeState();
	}

	private static readonly string[] RouletteLuckyPhrases =
	[
		"Didn't fire...",
		"Lucky me...",
		"I thought that was it...",
		"Still not dead...",
		"Luck is on my side!"
	];

	// Hands drag state (host)
	private GameObject _grabbedRoot;
	private string _grabbedBone = "";

	public void OnHandcuffed()
	{
		if ( !Networking.IsHost ) return;
		if ( Player.IsValid() )
		{
			FlushPendingGrenadeRemoval( Player, selectHands: false );
			if ( GrenadeReady || IsCookingGrenade )
				ThrowCookedGrenade( Player, 0f, switchToHands: false );
			ReleaseGrappleHook( Player, silent: true );
		FlushPendingMeleeThrow( Player, selectHands: false );
		ExtinguishHeldMatch( Player, dropOnGround: Player.IsValid() && (Player.Fake?.IsFaked ?? false), silent: true );
		}
		IsExtinguisherSpraying = false;
		_wasExtinguisherSpraying = false;
		FistsRaised = false;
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
		_dryFiredWhileHeld = false;
		ReleaseGrab();
	}

	private void HostCleanupOnDeathOrIncap( ZPlayer ply, bool isDeath )
	{
		ply.IsAiming = false;
		IsExtinguisherSpraying = false;
		_wasExtinguisherSpraying = false;
		FlushPendingGrenadeRemoval( ply, selectHands: false );
		FlushPendingMeleeThrow( ply, selectHands: false );
		ExtinguishHeldMatch( ply, dropOnGround: isDeath || (ply.Fake?.IsFaked ?? false), silent: true );
		ReleaseGrappleHook( ply, silent: true );
		if ( IsBlocking ) { IsBlocking = false; _lastBlockEndTime = Time.Now; }
		if ( GrenadeReady || IsCookingGrenade )
			ThrowCookedGrenade( ply, 0f, switchToHands: false );
		else if ( GrenadePinReadyAt > 0f )
			ResetGrenadeState();
		if ( IsReloading || _shotgunPhase != 0 || ShootgunReloadUntil > 0f )
		{
			IsReloading = false;
			_shotgunPhase = 0;
			ShootgunReloadUntil = 0f;
		}
		IsSuiciding = false;
		_meleeInAttack = false;
		_meleeHitConsumed = false;
		_meleeWeaponId = "";
		_burstRemaining = 0;
		_dryFiredWhileHeld = false;
		_holdActionProgress = 0f;
		_holdActionWeaponId = "";
		_pendingDeploySndAt = 0f;
		_doorCutTarget = null;
		_ragdollCutTarget = null;
		_doorCutProgress = 0f;
		if ( isDeath )
		{
			FistsRaised = false;
			_manualCyclePending.Clear();
			_spentCasingInChamber.Clear();
			_doubleBarrelShots.Clear();
			CuffedByConsumable = false;
		}
		ReleaseGrab();
	}

	private void FlushPendingGrenadeRemoval( ZPlayer ply, bool selectHands = false )
	{
		if ( !Networking.IsHost || _pendingRemoveGrenadeItem is null ) return;
		var spent = _pendingRemoveGrenadeItem;
		bool shouldHands = selectHands && _pendingSwitchToHandsAfterGrenade;
		_pendingRemoveGrenadeItem = null;
		_pendingRemoveGrenadeAt = 0f;
		_pendingSwitchToHandsAfterGrenade = false;
		GrenadeShowBody = true;
		if ( ply.IsValid() && ply.Inventory.IsValid() )
		{
			if ( spent.StackCount <= 0 && ply.Inventory.Items.Contains( spent ) )
				ply.Inventory.RemoveItem( spent );
			if ( shouldHands )
				ply.Inventory.SelectHands();
		}
	}

	private void Server_OnUpdateHost( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( Networking.IsHost && ply.Organism.IsValid() )
		{
			if ( ply.Organism.Alive )
			{
				_wasAliveHost = true;
				_afterDeathShotAt = 0f;
				_hasDeathShotPose = false;
				HostTick( ply, def, item );
			}
			else
			{
				// Exact sh_bullet.lua:588-594 ShootWeaponAfterDeath: run death cleanup ONCE on transition & cache live muzzle pose (#439 #13)
				if ( _wasAliveHost )
				{
					_wasAliveHost = false;
					if ( ply.NetInputAttack1 && def is { IsFirearm: true } && def.Id != "weapon_taser" && item is not null && item.FireMode != ZFireMode.Safe && !IsReloading )
					{
						if ( GetMuzzleTrace( ply, out var dp, out var da ) )
						{
							_deathShotPos = dp;
							_deathShotDir = da.ToRotation().Forward;
							_hasDeathShotPose = true;
						}
						_afterDeathShotAt = Time.Now + 0.1f;
					}
					HostCleanupOnDeathOrIncap( ply, isDeath: true );
				}
				if ( _afterDeathShotAt > 0f && Time.Now >= _afterDeathShotAt )
				{
					_afterDeathShotAt = 0f;
					if ( def is { IsFirearm: true } && def.Id != "weapon_taser" && item is not null && item.FireMode != ZFireMode.Safe )
						FireGun( ply, def, item );
					_hasDeathShotPose = false;
				}
			}
		}
	}

	private void HostTick( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		var org = ply.Organism;
		bool faked = ply.Fake?.IsFaked ?? false;

		if ( org.Otrub || !org.CanMove )
		{
			HostCleanupOnDeathOrIncap( ply, isDeath: false );
			return;
		}

		if ( !ply.NetInputAttack1 )
		{
			_dryFiredWhileHeld = false;
			_burstRemaining = 0; // Exact weapon_m16a2.lua: releasing LMB aborts remaining burst (#113)
		}

		// Delayed DeploySnd firing (sv_holster_deploy.lua:93-101, #182, #234)
		if ( _pendingDeploySndAt > 0f && Time.Now >= _pendingDeploySndAt )
		{
			_pendingDeploySndAt = 0f;
			if ( !string.IsNullOrEmpty( _pendingDeploySndPath ) )
				BroadcastRawSoundRpc( _pendingDeploySndPath, ply.GetEyeTransform().Position, 0.42f, _pendingDeploySndPitch );
		}

		// Pending deferred last-grenade removal after throw animation plays (#444 #3, #445 #3)
		if ( _pendingRemoveGrenadeItem is not null && Time.Now >= _pendingRemoveGrenadeAt )
			FlushPendingGrenadeRemoval( ply, selectHands: true );

		// Pending delayed detonator cleanup (ZPlacedExplosive.TriggerDetonate already handles Claymore 0.5s / IED 0.6s ringtone)
		if ( _pendingRemoteDetAt > 0f && Time.Now >= _pendingRemoteDetAt )
		{
			_pendingRemoteDetAt = 0f;
			if ( _pendingRemoteDetItem is not null && ply.Inventory.Items.Contains( _pendingRemoteDetItem ) )
				ply.Inventory.RemoveItem( _pendingRemoteDetItem );
			_pendingRemoteDetItem = null;
			_pendingRemoteDetId = Guid.Empty;
		}

		// Cancel pistol-only postures if holding non-pistol (#191)
		if ( ply.WeaponPosture is 7 or 8 && !IsPistolHold( def, _rigExact ) )
			ply.WeaponPosture = 0;

		// Cancel suicide if weapon does not allow it or long-gun suppressor makes trigger unreachable (shared.lua:1256)
		if ( IsSuiciding && (def is null || !def.CanSuicide || (def.IsFirearm && !IsPistolHold( def, _rigExact ) && item?.Suppressed == true)) )
			IsSuiciding = false;

		// Entering fake clears fists & blocking so LMB/RMB crawl cleanly (#189)
		if ( faked )
		{
			if ( FistsRaised ) FistsRaised = false;
			if ( IsBlocking ) { IsBlocking = false; _lastBlockEndTime = Time.Now; }
		}

		// Continuous blocking, fists sprint/class rules & progressive melee RMB CutDuct/NailPull (#108)
		if ( def?.Category == ZWeaponCategory.Hands && !faked )
		{
			if ( ply.PlayerClass == ZPlayerClassId.HeadcrabZombie )
			{
				// Zombie auto-raises claws whenever not carrying and never lowers (weapon_hands_sh.lua:1298,1761)
				if ( !_grabbedBody.IsValid() && !FistsRaised ) FistsRaised = true;
			}
			else if ( ply.PlayerClass == ZPlayerClassId.Furry )
			{
				if ( FistsRaised && ply.NetInputRun && ply.NetInputWalk )
				{
					FistsRaised = false;
					if ( IsBlocking ) { IsBlocking = false; _lastBlockEndTime = Time.Now; }
				}
			}
			else if ( FistsRaised && ply.NetInputRun )
			{
				// Exact weapon_hands_sh.lua: IN_SPEED lowers fists immediately (not vel > 150)
				FistsRaised = false;
				if ( IsBlocking ) { IsBlocking = false; _lastBlockEndTime = Time.Now; }
			}

			if ( IsBlocking && (!FistsRaised || !ply.NetInputAttack2 || (org.LArmAmputated && org.RArmAmputated)) )
			{
				IsBlocking = false;
				_lastBlockEndTime = Time.Now;
				BroadcastRawSoundRpc( "pwb2/weapons/mac11/draw.wav", ply.GetEyeTransform().Position, 0.35f, 1f );
			}
		}
		else if ( IsBlocking )
		{
			bool isExtBash = def?.Id == "weapon_hg_extinguisher" && item?.ModeFlag == 0;
			bool isMeleeBlock = def?.Category == ZWeaponCategory.Melee || def?.Id is "weapon_hg_mug" or "weapon_ram" || isExtBash;
			if ( !isMeleeBlock || !ply.NetInputAttack2 || _meleeInAttack || org.Stamina <= 90f || Time.Now < _lastBlockedHitTime + 3f )
			{
				IsBlocking = false;
				_lastBlockEndTime = Time.Now;
				BroadcastRawSoundRpc( "pwb2/weapons/mac11/draw.wav", ply.GetEyeTransform().Position, 0.35f, 1f );
			}
		}

		// Progressive RMB CutDuct / Claw Nail-Pull / Crowbar Pry (#108 item 4)
		bool cuttingHold = !faked && TryTickMeleeSecondaryHold( ply, def, item );
		if ( cuttingHold && IsBlocking )
		{
			IsBlocking = false;
			_lastBlockEndTime = Time.Now;
		}

		// Continuous auto-swing on Hands (fists raised) & Melee (Primary.Automatic = true, #108 item 8)
		if ( !faked && ply.NetInputAttack1 && Time.Now >= NextFireTime && !org.Handcuffed && ZGameManager.Current?.IsAttackLocked != true )
		{
			if ( def?.Category == ZWeaponCategory.Hands && FistsRaised && !_grabbedBody.IsValid() && !IsBlocking )
				HandleHandsPrimary( ply );
			else if ( def is not null && item is not null && (def.Category == ZWeaponCategory.Melee || def.Id is "weapon_hg_mug" or "weapon_ram") && !_meleeInAttack && _pendingMeleeThrowItem is null && !IsBlocking && !(def.Id is "weapon_hg_crowbar" or "weapon_hg_crowbar_gordon" && ply.NetInputUse) )
				PerformMelee( ply, def, item, primary: true );
		}

		// Progressive hold-to-use tools & explosives (Handcuff key, Duct Tape, Claymore RMB, BreachCharge, Door Wedge)
		TickHoldActions( ply, def, item, faked );
		TickActiveMatch( ply, def, item );

		// ADS state (exact shared.lua:342 — unified on IsFakeWeaponInUse so RagdollCombat inversion, bipod, consciousness & RMB stay 100% consistent!)
		bool canAds = def is not null && def.IsFirearm && !IsReloading && !IsSuiciding
			&& !IsWeaponSprinting( ply, ignoreAimToShoot: true )
			&& (IsPistolHold( def, _rigExact ) || !def.TwoHanded || (org.LArm <= 0.99f && org.RArm <= 0.99f))
			&& (!faked || (def.WorkWithFake && IsFakeWeaponInUse( ply )));
		bool nextAiming = canAds && ply.NetInputAttack2;
		if ( ply.IsAiming != nextAiming ) ply.IsAiming = nextAiming;

		// Mid-reload spent shell ejections (revolver dump at 0.50/0.56, double-barrel eject at 0.35; #207)
		if ( IsReloading && def is not null && item is not null )
		{
			float relDur = MathF.Max( ReloadDuration, 0.1f );
			float relPart = 1.15f - ((ReloadFinishTime - 0.05f) - Time.Now) / relDur;
			if ( def.IsRevolver && !_revolverDumpedThisReload && item.Drum is not null )
			{
				float dumpAt = def.Id == "weapon_revolver357" ? 0.56f : 0.50f;
				if ( relPart >= dumpAt )
				{
					_revolverDumpedThisReload = true;
					string revShell = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
					bool dumpedAny = false;
					for ( int i = 0; i < item.Drum.Length; i++ )
					{
						if ( item.Drum[i] == -1 )
						{
							item.Drum[i] = 0;
							dumpedAny = true;
							EjectShellFromWeapon( ply, def, Vector3.Down * 0.1f + ZMath.VectorRand( -0.15f, 0.15f ), revShell, 0.15f );
							BroadcastEjectShellRpc( revShell, false, 0.15f );
						}
					}
					if ( dumpedAny ) ply.Inventory.PushSync();
				}
			}
			else if ( def.Id is "weapon_doublebarrel" or "weapon_doublebarrel_short" && !_doubleBarrelEjectedThisReload && _doubleBarrelShots.TryGetValue( item, out int dbMidShots ) && dbMidShots > 0 && relPart >= 0.35f )
			{
				_doubleBarrelEjectedThisReload = true;
				string dbShell = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : "12x70";
				int cnt = Math.Clamp( dbMidShots, 1, 2 );
				for ( int i = 0; i < cnt; i++ )
				{
					EjectShellFromWeapon( ply, def, -ply.GetEyeTransform().Forward * 0.35f + ZMath.VectorRand( -0.15f, 0.15f ), dbShell, 0.35f );
					BroadcastEjectShellRpc( dbShell, true, 0.35f );
				}
				_doubleBarrelShots.Remove( item );
			}
		}

		// Finish reload 50ms early with 0.1s post-reload cooldown (sh_reload.lua:116-123, 454-456; #207)
		if ( IsReloading && Time.Now >= ReloadFinishTime - 0.05f )
		{
			CompleteReload( ply, def, item );
		}

		// Automatic fire or burst for AI bots & listen-host local player (remote human players fire via per-shot RequestFireShotRpc with exact shot-time state)
		if ( (ply.IsBot || ply.IsLocalHuman) && def is not null && def.IsFirearm && def.Id != "weapon_taser" && item is not null && !IsReloading && Time.Now >= DeployUntil )
		{
			if ( _burstRemaining > 0 && Time.Now >= NextFireTime )
			{
				if ( !CanFireFirearmNow( ply, def, item, faked ) )
				{
					_burstRemaining = 0;
				}
				else
				{
					_burstRemaining--;
					if ( ply.PlayerData.IsValid() ) ply.PlayerData.LastAttackedAt = Time.Now;
					if ( !FireGun( ply, def, item ) )
						_burstRemaining = 0;
					else if ( _burstRemaining == 0 )
						NextFireTime = MathF.Max( NextFireTime, Time.Now + 0.2f );
				}
			}
			else if ( ply.NetInputAttack1 && item.FireMode == ZFireMode.Auto && !_dryFiredWhileHeld && Time.Now >= NextFireTime )
			{
				if ( CanFireFirearmNow( ply, def, item, faked ) )
				{
					if ( ply.PlayerData.IsValid() ) ply.PlayerData.LastAttackedAt = Time.Now;
					if ( !FireGun( ply, def, item ) )
						_dryFiredWhileHeld = true;
				}
			}
		}

		// Grenade cook-off in hand! (Molotov shatters & ignites holder at 5s instead of fizzling out; Snowball/Bugbait never cook off; #141, #439 #9)
		if ( IsCookingGrenade )
		{
			string gid = !string.IsNullOrEmpty( _armedGrenadeId ) ? _armedGrenadeId : (def?.Id ?? "");
			if ( gid == "weapon_hg_molotov_tpik" )
			{
				if ( Time.Now - CookStartTime >= 5.0f )
					ShatterMolotovInHand( ply );
			}
			else if ( gid is not ("weapon_hg_snowball" or "weapon_hg_bugbait") )
			{
				float fuse = GetGrenadeFuse( gid );
				if ( Time.Now - CookStartTime >= fuse )
					ThrowCookedGrenade( ply, 0f );
			}
		}

		// Extinguisher continuous spray (256 HU wall-safe trace -> 32 HU radius around hit, O2 choke, tracked client loop + broadcast CO2 cloud; #141, #434 #9, #439 #10, #454 #4)
		bool sprayingNow = def?.Id == "weapon_hg_extinguisher" && item is not null && item.ModeFlag == 1 && ply.NetInputAttack1 && item.MedPool > 0f
			&& !org.Handcuffed && !faked && ZGameManager.Current?.IsAttackLocked != true;
		IsExtinguisherSpraying = sprayingNow;
		if ( sprayingNow != _wasExtinguisherSpraying )
		{
			_wasExtinguisherSpraying = sprayingNow;
			if ( def?.Id == "weapon_hg_extinguisher" && item?.ModeFlag == 1 )
				BroadcastWeaponAnimRpc( sprayingNow ? "HoseSpray" : "HoseIdle", 0f, true, false, 0.06f );
		}
		if ( sprayingNow && Time.Now >= _nextExtinguishTick )
		{
			_nextExtinguishTick = Time.Now + 0.1f;
			item.MedPool = Math.Max( 0f, item.MedPool - 0.8f );
			var eye = ply.GetEyeTransform();
			var extTr = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 256f ), ply )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			var sprayCenter = extTr.Hit ? extTr.HitPosition : (eye.Position + eye.Forward * 180f);
			BroadcastExtinguisherSprayFxRpc( eye.Position + eye.Forward * MathF.Min( 36f, extTr.Distance * 0.45f ), eye.Forward );
			if ( Time.Now >= _nextExtinguishSync || item.MedPool <= 0f )
			{
				_nextExtinguishSync = Time.Now + 0.45f;
				ply.Inventory.PushSync();
			}
			var fires = ZFireZone.GetAllInScene( Scene );
			for ( int fi = fires.Count - 1; fi >= 0; fi-- )
			{
				var fire = fires[fi];
				if ( fire.IsValid() && fire.WorldPosition.DistanceSquared( sprayCenter ) < 64f * 64f )
					fire.Extinguish( 35f );
			}
			var players = ZPlayer.GetAllInScene( Scene );
			for ( int pi = 0; pi < players.Count; pi++ )
			{
				var other = players[pi];
				if ( other.IsValid() && other != ply && other.WorldPosition.DistanceSquared( sprayCenter ) < 52f * 52f && other.Organism.IsValid() )
				{
					other.Organism.BurnUntil = Time.Now;
					other.Organism.IsSprayedAt = true;
					if ( !other.Organism.HoldingBreath )
						other.Organism.O2 = MathF.Max( 0f, other.Organism.O2 - 0.25f );
				}
			}
		}

		TickGrappleHook( ply, def, faked );
		TickMeleeSwing( ply, def, item );
		TickPendingMeleeThrow( ply, def, item );
		TickGrenadeState( ply, def );
		TickShotgunReload( ply, def, item );
		TickHandsCarryPhysics( ply, def, faked );
	}

	

	private static bool IsFiniteVec3( Vector3 v )
		=> float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	// Unified server-authoritative handler for every remote human firearm shot (single, full-auto, burst).
	// Strictly enforces RPM, ammo, posture/sprint gates, and validates client barrel against freshly computed server barrel.
	private void Server_RequestFireShot(
		int shotSeq, Angles eye, Vector3 muzzlePos, Vector3 muzzleDir, bool hasMuzzle,
		bool aiming, float lean, bool crouch, float clientViewTime, bool predictedWorldImpact )
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || ply.IsBot || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) return;
		if ( Rpc.Caller is not null && ply.Network.Owner is not null && Rpc.Caller != ply.Network.Owner ) return;
		if ( ZGameManager.Current?.IsAttackLocked == true ) return;

		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is not { IsFirearm: true } || item is null ) return;
		if ( IsReloading || ShootgunReloadUntil > Time.Now || Time.Now < DeployUntil || IsSuiciding ) return;
		if ( ply.Organism.Handcuffed || !ply.Organism.CanMove ) return;
		if ( ply.Organism.RArmAmputated && def.TwoHanded ) return;
		if ( item.FireMode == ZFireMode.Safe ) return;

		const float jitterGrace = 0.025f;
		if ( Time.Now + jitterGrace < NextFireTime ) return;

		bool faked = ply.Fake?.IsFaked == true;
		if ( !faked && ply.NetInputUse ) return;

		ply.Server_ApplyShotViewState( eye, lean, crouch );

		var org = ply.Organism;
		bool canAds = !IsReloading && !IsSuiciding && ShootgunReloadUntil <= Time.Now
			&& !IsWeaponSprinting( ply, ignoreAimToShoot: true )
			&& (IsPistolHold( def, _rigExact ?? _curExact ) || !def.TwoHanded || (org.LArm <= 0.99f && org.RArm <= 0.99f))
			&& (!faked || (def.WorkWithFake && (IsFakeWeaponInUse( ply ) || aiming)));
		bool nextAiming = canAds && aiming;
		if ( ply.IsAiming != nextAiming ) ply.IsAiming = nextAiming;

		if ( faked && (!def.WorkWithFake || !IsFakeWeaponInUse( ply ) || ply.Fake.Power < 0.4f || org.Consciousness < 0.4f) ) return;
		if ( IsWeaponSprinting( ply, ignoreAimToShoot: false ) ) return;

		RefreshFirearmPoseForShot( ply, def, item, ply.SyncedEyeAngles, ply.IsAiming, ply.LeanAmount, ply.IsCrouching, out Vector3 srvPos, out Vector3 srvDir );
		Vector3 finalPos = srvPos;
		Vector3 finalDir = srvDir;

		if ( hasMuzzle && IsFiniteVec3( muzzlePos ) && IsFiniteVec3( muzzleDir ) && muzzleDir.LengthSquared > 0.01f )
		{
			Vector3 cDir = muzzleDir.Normal;
			Vector3 posDelta = muzzlePos - srvPos;
			const float maxPosDelta = 14f;
			finalPos = posDelta.LengthSquared > maxPosDelta * maxPosDelta
				? (srvPos + posDelta.Normal * maxPosDelta)
				: muzzlePos;

			if ( finalPos.DistanceSquared( srvPos ) > 1f && Scene.IsValid() )
			{
				var wallTr = IgnoreSelf( Scene.Trace.Ray( srvPos, finalPos ), ply )
					.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
				if ( wallTr.Hit )
					finalPos = wallTr.Distance > 1.5f ? (wallTr.HitPosition - wallTr.Direction * 1.5f) : srvPos;
			}

			float maxConeDeg = ply.IsAiming ? 8f : 10f;
			float dot = Math.Clamp( Vector3.Dot( srvDir, cDir ), -1f, 1f );
			float angDeg = MathF.Acos( dot ) * (180f / MathF.PI);
			if ( angDeg <= maxConeDeg )
			{
				finalDir = cDir;
			}
			else if ( angDeg > 0.001f )
			{
				float t = maxConeDeg / angDeg;
				float rad = angDeg * (MathF.PI / 180f);
				float sinRad = MathF.Sin( rad );
				finalDir = sinRad > 1e-4f
					? ((srvDir * MathF.Sin( (1f - t) * rad ) + cDir * MathF.Sin( t * rad )) / sinRad).Normal
					: srvDir;
			}
		}

		if ( ply.PlayerData.IsValid() ) ply.PlayerData.LastAttackedAt = Time.Now;
		if ( def.Id == "weapon_taser" )
		{
			FireTaser( ply, def, item, hasValidatedMuzzle: true, validatedPos: finalPos, validatedDir: finalDir );
			return;
		}
		FireGun( ply, def, item, shotSeq,
			hasValidatedMuzzle: true,
			validatedMuzzlePos: finalPos,
			validatedMuzzleDir: finalDir,
			clientViewTime: float.IsFinite( clientViewTime ) ? clientViewTime : 0f,
			fromRemoteShot: true,
			predictedWorldImpact: predictedWorldImpact );
	}

	public void HostPrimaryPressed( int shotSeq = 0, Angles eyeAngles = default )
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) return;
		if ( !ply.IsBot && !ply.IsLocalHuman ) ply.Server_ApplyReportedEyeAngles( eyeAngles );
		if ( ZGameManager.Current?.IsAttackLocked == true ) return;
		if ( Time.Now < NextFireTime ) return;
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is null || item is null ) return;

		if ( ply.Organism.Handcuffed && def.Id != "weapon_handcuffs_key" ) return;
		if ( ply.Organism.RArmAmputated && def.TwoHanded ) return;
		bool faked = ply.Fake?.IsFaked == true;
		// CRITICAL Crawling Parity (#189): block Hands & !WorkWithFake weapons while faked so LMB only reaches arms to crawl!
		if ( faked && (def.Category == ZWeaponCategory.Hands || !def.WorkWithFake || (def.IsFirearm && !IsFakeWeaponInUse( ply ))) ) return;
		if ( faked && (ply.Fake.Power < 0.4f || ply.Organism.Consciousness < 0.4f) ) return;

		if ( ply.PlayerData.IsValid() && (def.IsFirearm || def.Category == ZWeaponCategory.Melee || def.Id is "weapon_hg_mug" or "weapon_ram") )
			ply.PlayerData.LastAttackedAt = Time.Now;

		// Handle special items cleanly regardless of ZWeaponDatabase category
		if ( def.Id == "weapon_traitor_poison_consumable" )
		{
			UseTraitorItem( ply, def, item, secondary: false );
			NextFireTime = Time.Now + 0.25f;
			return;
		}
		if ( def.Id == "weapon_hg_mug" )
		{
			PerformMelee( ply, def, item, primary: true );
			return;
		}
		if ( def.Id == "weapon_taser" )
		{
			if ( IsReloading || ShootgunReloadUntil > Time.Now || Time.Now < DeployUntil || IsWeaponSprinting( ply ) ) return;
			if ( item.FireMode == ZFireMode.Safe )
			{
				BroadcastRawSoundRpc( "weapons/ump45/ump45_fireselect.wav", ply.GetEyeTransform().Position, 0.5f, 1f );
				ply.ChatNotice( "Safety is ON. Press [B] to switch fire mode.", ZNotifyTone.Neutral );
				NextFireTime = Time.Now + 0.25f;
				return;
			}
			FireTaser( ply, def, item );
			return;
		}

		switch ( def.Category )
		{
			case ZWeaponCategory.Hands:
				HandleHandsPrimary( ply );
				break;
			case ZWeaponCategory.Melee:
				PerformMelee( ply, def, item, primary: true );
				break;
			case ZWeaponCategory.Medicine:
			case ZWeaponCategory.Consumable:
				UseMedicine( ply, item, ply.Organism );
				NextFireTime = Time.Now + 0.55f;
				break;
			case ZWeaponCategory.Grenade:
				StartGrenadePull( ply, low: false );
				break;
			case ZWeaponCategory.Explosive:
				UseExplosiveWeapon( ply, def, item, secondary: false );
				if ( def.Id != "weapon_breachcharge" && !(def.Id == "weapon_claymore" && !item.IedPlanted) )
					NextFireTime = Time.Now + 0.8f;
				break;
			case ZWeaponCategory.Traitor:
				UseTraitorItem( ply, def, item, secondary: false );
				NextFireTime = Time.Now + 0.6f;
				break;
			case ZWeaponCategory.Tool:
				UseToolItem( ply, def, item, secondary: false );
				break;
			default:
				if ( def.IsFirearm )
				{
					if ( ply.NetInputUse && !faked )
					{
						PerformButtstockBash( ply, def );
						return;
					}
					if ( IsWeaponSprinting( ply ) || ShootgunReloadUntil > Time.Now || Time.Now < DeployUntil ) return;
					if ( item.FireMode == ZFireMode.Safe )
					{
						BroadcastRawSoundRpc( "weapons/ump45/ump45_fireselect.wav", ply.GetEyeTransform().Position, 0.5f, 1f );
						ply.ChatNotice( "Safety is ON. Press [B] to switch fire mode.", ZNotifyTone.Neutral );
						NextFireTime = Time.Now + 0.25f;
						return;
					}
					bool fired = FireGun( ply, def, item, shotSeq );
					if ( fired && item.FireMode == ZFireMode.Burst && (ply.IsBot || ply.IsLocalHuman) )
						_burstRemaining = 2;
					else if ( !fired )
					{
						_burstRemaining = 0;
						_dryFiredWhileHeld = true;
					}
				}
				break;
		}
	}

	private void Server_RequestPrimaryReleased()
	{
		_dryFiredWhileHeld = false;
		_burstRemaining = 0;
		if ( !Player.IsValid() ) return;
		if ( (GrenadeReady || IsCookingGrenade) && !GrenadeLowThrow ) ThrowCookedGrenade( Player, 800f );
		else if ( GrenadePinReadyAt > 0f && !GrenadeLowThrow ) { ResetGrenadeState(); _grenadePullCdUntil = Time.Now + 0.25f; BroadcastWeaponAnimRpc( "idle", 0f, true, false, 0.08f ); }
	}

	private void Server_RequestSecondaryPressed()
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) return;
		if ( ply.Organism.Handcuffed ) return;
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is null || item is null ) return;
		bool faked = ply.Fake?.IsFaked == true;
		// CRITICAL Crawling Parity (#189): block Hands & !WorkWithFake on RMB while faked!
		if ( faked && (def.Category == ZWeaponCategory.Hands || !def.WorkWithFake || ply.Fake.Power < 0.4f || ply.Organism.Consciousness < 0.4f) ) return;

		if ( def.Id is "weapon_hg_mug" or "weapon_ram" )
		{
			if ( ply.Organism.Stamina > 90f && !_meleeInAttack && Time.Now - BlockStartTime >= 1f && Time.Now >= _lastBlockedHitTime + 3f )
			{
				IsBlocking = true;
				BlockStartTime = Time.Now;
				BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", ply.GetEyeTransform().Position, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );
				ApplyGunPunchToOwner( ply, new Angles( -2f, 0f, 3f ) );
			}
			return;
		}
		if ( def.Id == "weapon_traitor_poison_consumable" )
		{
			UseTraitorItem( ply, def, item, secondary: true );
			NextFireTime = Time.Now + 0.25f;
			return;
		}

		switch ( def.Category )
		{
			case ZWeaponCategory.Hands:
				HandleHandsSecondary( ply );
				break;
			case ZWeaponCategory.Melee:
				// Exact weapon_hammer.lua:272-337: Mode 0 RMB directly nails doors/faked ragdolls without Stamina>90 block lockout (#439 #3, #445 #2)
				if ( def.Id == "weapon_hammer" && item.ModeFlag == 0 && !_meleeInAttack && Time.Now >= NextFireTime )
				{
					var hEye = ply.GetEyeTransform();
					var hTr = IgnoreSelf( Scene.Trace.Sphere( 4.5f, hEye.Position, hEye.Position + hEye.Forward * 75f ), ply )
						.WithoutTags( "effect", "trigger", "pickup" ).Run();
					if ( hTr.Hit && (hTr.GameObject?.GetComponentInParent<ZDoor>().IsValid() == true
						|| hTr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer?.Fake.IsValid() == true) )
					{
						PerformMelee( ply, def, item, primary: false );
						break;
					}
				}
				if ( ply.Organism.Stamina > 90f && !_meleeInAttack && Time.Now - BlockStartTime >= 1f && Time.Now >= _lastBlockedHitTime + 3f )
				{
					IsBlocking = true;
					BlockStartTime = Time.Now;
					BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", ply.GetEyeTransform().Position, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );
					ApplyGunPunchToOwner( ply, new Angles( -2f, 0f, 3f ) );
				}
				break;
			case ZWeaponCategory.Medicine:
			case ZWeaponCategory.Consumable:
				if ( Time.Now >= NextFireTime )
				{
					var targetOrg = FindLookedOrganism( ply, 75f );
					if ( targetOrg is not null ) UseMedicine( ply, item, targetOrg );
					else ply.ChatNotice( "Move closer to treat someone else.", ZNotifyTone.Neutral );
					NextFireTime = Time.Now + 0.6f;
				}
				break;
			case ZWeaponCategory.Grenade:
				if ( ZGameManager.Current?.IsAttackLocked == true ) return;
				if ( ply.NetInputUse && !GrenadeReady && !IsCookingGrenade && !IsNoSpoonGrenade( def.Id ) && def.Id is not ("weapon_hg_snowball" or "weapon_hg_bugbait") && TryPlaceGrenadeTripwire( ply, def, item ) )
					break;
				StartGrenadePull( ply, low: true );
				break;
			case ZWeaponCategory.Explosive:
				if ( ZGameManager.Current?.IsAttackLocked == true ) return;
				UseExplosiveWeapon( ply, def, item, secondary: true );
				break;
			case ZWeaponCategory.Traitor:
				if ( ZGameManager.Current?.IsAttackLocked == true ) return;
				UseTraitorItem( ply, def, item, secondary: true );
				break;
			case ZWeaponCategory.Tool:
				if ( ZGameManager.Current?.IsAttackLocked == true && def.Id != "weapon_walkie_talkie" ) return;
				UseToolItem( ply, def, item, secondary: true );
				break;
		}
	}

	private void Server_RequestSecondaryReleased()
	{
		if ( IsBlocking )
		{
			IsBlocking = false;
			_lastBlockEndTime = Time.Now;
			if ( Player.IsValid() )
				BroadcastRawSoundRpc( "pwb2/weapons/mac11/draw.wav", Player.GetEyeTransform().Position, 0.35f, 1f );
		}
		if ( !_grabPinned ) ReleaseGrab();
		if ( !Player.IsValid() ) return;
		if ( (GrenadeReady || IsCookingGrenade) && GrenadeLowThrow ) ThrowCookedGrenade( Player, 400f );
		else if ( GrenadePinReadyAt > 0f && GrenadeLowThrow ) { ResetGrenadeState(); _grenadePullCdUntil = Time.Now + 0.25f; BroadcastWeaponAnimRpc( "idle", 0f, true, false, 0.08f ); }
	}

	private bool FireGun(
		ZPlayer ply, ZWeaponDef def, ZWeaponItem item, int shotSeq = 0,
		bool hasValidatedMuzzle = false, Vector3 validatedMuzzlePos = default, Vector3 validatedMuzzleDir = default,
		float clientViewTime = 0f, bool fromRemoteShot = false, bool predictedWorldImpact = false )
	{
		if ( IsReloading ) return false;
		var eye = ply.GetEyeTransform();

		// Furry class refuses suicide (shared.lua:534)
		if ( IsSuiciding && ply.PlayerClass == ZPlayerClassId.Furry )
		{
			ply.Notify( "I... I can't do it...", ZNotifyTone.Neutral, 3f );
			NextFireTime = Time.Now + 0.5f;
			return false;
		}

		bool manualCycle = IsManualCycle( def );

		// Revolver drum logic (Russian roulette! weapon_osapb is break-action 4-shot, not revolver)
		if ( def.IsRevolver && def.Id != "weapon_osapb" )
		{
			int effRevClip = ZInventory.GetEffectiveClipSize( item, def );
			int drumLen = Math.Clamp( effRevClip > 0 ? effRevClip : 6, 1, 6 );
			if ( item.Drum is null || item.Drum.Length < drumLen )
			{
				item.Drum = new int[drumLen];
				for ( int i = 0; i < drumLen; i++ ) item.Drum[i] = i < item.Clip ? 1 : 0;
			}
			int chamber = item.Drum[0];
			var shifted = new int[drumLen];
			for ( int i = 0; i < drumLen; i++ ) shifted[i] = item.Drum[(i + 1) % drumLen];
			item.Drum = shifted;
			DrumRollCounter++;
			if ( chamber != 1 || item.Clip <= 0 )
			{
				PlayDryFireSound( ply, def );
				NextFireTime = Time.Now + 0.25f;
				if ( IsSuiciding && item.DrumRolled && item.Clip > 0 )
				{
					ply.Organism.AddNaturalAdrenaline( MathF.Max( 1.5f, item.Clip ) );
					ply.Notify( Game.Random.FromArray( RouletteLuckyPhrases ), ZNotifyTone.Warn, 3f );
				}
				ply.Inventory.PushSync();
				return false;
			}
			item.Drum[drumLen - 1] = -1;
			item.Clip = Math.Max( 0, item.Clip - 1 );
		}
		else if ( def.SupportsChamber && !(_curExact?.OpenBolt ?? false) )
		{
			if ( !item.Chambered )
			{
				if ( manualCycle && (item.Clip > 0 || _spentCasingInChamber.Contains( item )) )
				{
					if ( ply.IsBot )
					{
						HostReloadOrCycle();
						return false;
					}
					PlayDryFireSound( ply, def );
					NextFireTime = Time.Now + 0.25f;
					if ( Time.Now >= _nextCycleHintTime )
					{
						_nextCycleHintTime = Time.Now + 2.5f;
						ply.ChatNotice( "Chamber empty — press [R] to cycle.", ZNotifyTone.Neutral );
					}
					return false;
				}
				if ( !manualCycle && item.Clip > 0 )
				{
					item.Clip--;
					item.Chambered = true;
				}
				else
				{
					PlayDryFireSound( ply, def );
					NextFireTime = Time.Now + 0.22f;
					return false;
				}
			}
			item.Chambered = false;
			if ( manualCycle ) _spentCasingInChamber.Add( item );
			else if ( item.Clip > 0 ) { item.Clip--; item.Chambered = true; }
		}
		else
		{
			if ( manualCycle && _manualCyclePending.Contains( item ) )
			{
				if ( ply.IsBot )
				{
					HostReloadOrCycle();
					return false;
				}
				PlayDryFireSound( ply, def );
				NextFireTime = Time.Now + 0.25f;
				if ( Time.Now >= _nextCycleHintTime )
				{
					_nextCycleHintTime = Time.Now + 2.5f;
					ply.ChatNotice( "Spent casing in chamber — press [R] to cycle.", ZNotifyTone.Neutral );
				}
				return false;
			}
			if ( item.Clip <= 0 )
			{
				PlayDryFireSound( ply, def );
				NextFireTime = Time.Now + 0.25f;
				return false;
			}
			item.Clip--;
			// Track last spent casing on manual open-bolt guns (exclude 1-shot musket/ptrd/flintlock/crossbow/bow; #207, #445 #1)
			if ( manualCycle && def.Id is not ("weapon_flintlock" or "weapon_musket" or "weapon_ptrd" or "weapon_hg_crossbow" or "weapon_hg_bow") )
			{
				_manualCyclePending.Add( item );
				_spentCasingInChamber.Add( item );
			}
		}

		if ( def.Id is "weapon_doublebarrel" or "weapon_doublebarrel_short" )
			_doubleBarrelShots[item] = Math.Min( 2, _doubleBarrelShots.GetValueOrDefault( item ) + 1 );

		// Instant double-tap on double-barrel shotguns (Wait == 0f in Lua; #113, #139)
		float rawWait = def.Id is "weapon_doublebarrel" or "weapon_doublebarrel_short"
			? 0f
			: (_curExact?.Wait > 0.005f ? _curExact.Wait : def.FireDelay);
		float shotInterval = rawWait * 1.1f;
		if ( fromRemoteShot )
		{
			float anchor = MathF.Max( Time.Now, NextFireTime );
			if ( anchor > Time.Now + 0.05f ) anchor = Time.Now + 0.05f;
			NextFireTime = anchor + shotInterval;
		}
		else
		{
			NextFireTime = Time.Now + shotInterval;
		}

		var ammo = ZAmmoDatabase.Get( def.AmmoType );

		// Exact shared.lua:632-646: 12/70 Blank dry-fires cleanly without EmitShoot/FireBullet/PrimarySpread (#113)
		if ( ammo.IsBlank || string.Equals( ammo.Key, "12/70blank", StringComparison.OrdinalIgnoreCase ) )
		{
			PlayDryFireSound( ply, def );
			ply.Inventory.PushSync();
			return true;
		}

		bool isSuppressed = (item.Suppressed || def.Suppressed || IsIntegrallySuppressed( def.Id ))
			&& def.Id is not ("weapon_tmp" or "weapon_hg_crossbow" or "weapon_hg_bow");
		float dmgMul = GetDamageMultiplier( def.Id );
		float penMul = GetPenetrationMultiplier( def.Id );
		float rawDmg = (ammo.Damage > 0f ? ammo.Damage : (def.DamageOverride ?? 25f)) * dmgMul;
		float dmg = rawDmg * (isSuppressed ? 0.9f : 1f);
		float pen = (ammo.Penetration > 0f ? ammo.Penetration : (def.PenetrationOverride ?? 6f)) * penMul;
		// Separate weapon Primary.Force (GetPrimaryMul) vs ammo Force2 (mul2) vs bullet.Force = ammoForce / 1.5 (#113)
		float wepForce = _curExact?.Force > 0.1f ? _curExact.Force : (def.ForceOverride ?? ammo.Force);
		float ammoForce = ammo.Force > 0f ? ammo.Force : wepForce;
		// Prefer ammo.NumPellets > 0 over def.PelletsOverride so 10-pellet KS-23 & 1-pellet slugs/RIP work (#113, #139)
		int pellets = ammo.NumPellets > 0 ? ammo.NumPellets : (def.PelletsOverride ?? 1);
		if ( pellets <= 0 ) pellets = (def.Category == ZWeaponCategory.Shotgun && ammo.IsBuckshot) ? 8 : 1;

		bool autoEject = !manualCycle && !(def.IsRevolver && def.Id != "weapon_osapb") && def.Category != ZWeaponCategory.Launcher
			&& def.Id is not ("weapon_hg_bow" or "weapon_hg_crossbow" or "weapon_doublebarrel" or "weapon_doublebarrel_short" or "weapon_tranquilizer" or "weapon_osapb" or "weapon_flintlock" or "weapon_musket");
		string shellKey = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
		float muzzleScale = GetCaliberMuzzleScale( def, ammo, isSuppressed );
		bool hasBarrelSup = !string.IsNullOrEmpty( item.BarrelId ) && item.BarrelId.Contains( "supressor", StringComparison.OrdinalIgnoreCase );

		// Suicide execution!
		if ( IsSuiciding )
		{
			if ( autoEject ) EjectShellFromWeapon( ply, def, eye.Right, shellKey );
			BroadcastShotFxRpc( 0, def.Id, isSuppressed, eye.Position + eye.Forward * 6f, eye.Forward, eye.Right, ammoForce, pellets, def.FireSound ?? "", shellKey, def.Category == ZWeaponCategory.Shotgun, !autoEject, muzzleScale );
			ply.Inventory.PushSync();

			ply.Organism.LastDeathCause = $"Self-inflicted gunshot ({def.Name})";
			ply.Organism.ApplyDamage( new ZDamageRequest
			{
				Amount = (ammo.IsRubber || ammo.IsTranquilizer) ? dmg : MathF.Max( dmg * pellets * 2f, 160f ),
				Type = ZDamageType.Bullet | ZDamageType.Sniper,
				Position = eye.Position,
				Origin = eye.Position + eye.Forward * 10f,
				Direction = -eye.Forward,
				BoneName = "head",
				HitGroup = ZHitGroup.Head,
				Attacker = ply.GameObject,
				WeaponId = def.Id,
				Penetration = MathF.Max( pen, 25f ),
				IsRubber = ammo.IsRubber,
				IsTranquilizer = ammo.IsTranquilizer || def.Id == "weapon_tranquilizer"
			} );
			IsSuiciding = false;
			return true;
		}

		// Spray ramp & decoupled recoil
		if ( Time.Now - _lastShotTime > rawWait * 1.1f + 0.3f ) _sprayCount = 0;
		_lastShotTime = Time.Now;
		_sprayCount++;

		// Exact barrel-true muzzle trace (sh_bullet.lua:457-517) + anti-wall-clip back-trace
		// Note: Do NOT ignore "player"/"ragdoll" on clipTr so point-blank enemies in barrel range are hit (#113)!
		Vector3 muzzlePos;
		Vector3 muzzleDir;
		if ( _hasDeathShotPose )
		{
			muzzlePos = _deathShotPos;
			muzzleDir = _deathShotDir.LengthSquared > 0.01f ? _deathShotDir.Normal : eye.Forward;
			_hasDeathShotPose = false;
		}
		else if ( hasValidatedMuzzle )
		{
			muzzlePos = validatedMuzzlePos;
			muzzleDir = validatedMuzzleDir.LengthSquared > 0.01f ? validatedMuzzleDir.Normal : eye.Forward;
		}
		else
		{
			Angles shotEye = ply.IsLocalHuman ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
			float shotLean = ply.IsLocalHuman ? ply.LocalLean : ply.LeanAmount;
			RefreshFirearmPoseForShot( ply, def, item, shotEye, ply.EffectiveAiming, shotLean, ply.IsCrouching, out muzzlePos, out muzzleDir );
		}
		if ( !ply.IsLocalHuman )
		{
			_lastShootRealTime = Time.Now;
			_lastForce = ammoForce;
			_lastNumBullet = Math.Max( 1, pellets );
		}
		var fxMuzzlePos = hasBarrelSup ? (muzzlePos + muzzleDir * 10f) : muzzlePos;
		var (_, backPt, _) = ZMath.DistanceToLine( muzzlePos, muzzlePos - muzzleDir * 50f, eye.Position );
		var clipTr = IgnoreSelf( Scene.Trace.Ray( backPt, muzzlePos ), ply )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		// Back off 2.5u on point-blank hits so physical/hitscan bullets never start solid inside an enemy head/capsule
		var bulletSrc = clipTr.Hit
			? (clipTr.Distance > 2.5f ? (clipTr.HitPosition - clipTr.Direction * 2.5f) : backPt)
			: muzzlePos;

		// Layered Z-City EmitShoot (16-ray indoor blend, triple-stack, DistSound delay) is broadcast once with muzzle/visual/shell FX at the end of the shot
		_suppressorHeat = MathF.Min( _suppressorHeat + 0.2f, 60f );
		if ( autoEject )
		{
			EjectShellFromWeapon( ply, def, eye.Right, shellKey );
			string secLink = GetSecShellKey( def.Id );
			if ( !string.IsNullOrEmpty( secLink ) )
				EjectShellFromWeapon( ply, def, eye.Right * 0.85f + Vector3.Down * 0.2f, secLink, 0.75f );
		}
		if ( ply.Fake?.IsFaked == true )
			ply.Fake.ApplyRecoilImpulse( muzzleDir, wepForce, pellets );

		// Right arm broken pain on shooting
		if ( ply.Organism.RArm > 0f )
			ply.Organism.PainAdd += ply.Organism.RArm * ammoForce * 0.1f * pellets;

		// PTRD anti-tank rifle knockdown whenever NOT bipod-rested (weapon_ptrd.lua:234-248, #113)!
		if ( def.Id == "weapon_ptrd" && !ply.IsRestingBipod && ply.Fake?.IsFaked != true )
		{
			ply.Organism.LightStunPlayer( 1.2f );
			ply.Fake?.EnterFake( true, -eye.Forward * 18000f );
		}

		// RPG launcher rocket
		if ( def.Category == ZWeaponCategory.Launcher && def.Id != "weapon_ags_30_handheld" )
		{
			ZRpgRocket.Spawn( Scene, bulletSrc, muzzleDir, ply.GameObject, def.Id );
		}
		else
		{
			// Exact sh_bullet.lua:715: (ammotype.Spread or Primary.Spread or 0) * 3 — zero artificial spread on rifles/pistols/slugs!
			float baseSpread = ammo.PelletSpread > 0f
				? ammo.PelletSpread
				: (_curExact is not null ? _curExact.Spread.x : (ammo.IsBuckshot ? 0.01f : 0f));
			float spread = baseSpread * 3f;
			ZBallistics.Fire( Scene, new ZBulletParams
			{
				Origin = bulletSrc,
				Direction = muzzleDir,
				Damage = dmg,
				Force = ammoForce / 1.5f,
				Penetration = pen,
				Diameter = ammo.DiameterMm,
				SpeedMeters = ammo.SpeedMeters,
				Spread = spread,
				Pellets = pellets,
				IsBuckshot = ammo.IsBuckshot && pellets > 1,
				IsRubber = ammo.IsRubber,
				IsTranquilizer = ammo.IsTranquilizer || def.Id == "weapon_tranquilizer",
				Suppressed = isSuppressed,
				Attacker = ply.GameObject,
				WeaponId = def.Id,
				ShooterPlayer = ply,
				IsExplosive = ammo.IsExplosive || def.Id == "weapon_ags_30_handheld",
				IsIncendiary = (def.AmmoType?.Contains( "Incendiary", StringComparison.OrdinalIgnoreCase ) ?? false) || (ammo.Key?.Contains( "incendiary", StringComparison.OrdinalIgnoreCase ) ?? false),
				AirResistMul = ammo.AirResistMul,
				AmmoType = def.AmmoType,
				MassGrams = ammo.MassGrams,
				DontUsePhysBullets = def.Id == "weapon_zoraki",
				ClientViewTime = clientViewTime,
				SkipWorldImpactSteamId = (predictedWorldImpact && shotSeq > 0 && !ply.IsBot && !ply.IsLocalHuman)
					? (ulong)(ply.Network.Owner?.SteamId ?? 0UL)
					: 0UL
			} );
		}

		// Apply exact sh_spray.lua recoil on shooter + one consolidated broadcast for fire audio, muzzle flash, 3P flinch, fire anim & shell (#217)
		if ( ply.IsLocalHuman )
			ApplyPrimarySpreadLocal( ply, def, item, rawDmg, wepForce, ammoForce, pellets, _sprayCount );
		else if ( !ply.IsBot )
			OnFiredExactClientRpc( rawDmg, wepForce, ammoForce, pellets, _sprayCount, shotSeq );
		BroadcastShotFxRpc( shotSeq, def.Id, isSuppressed, fxMuzzlePos, muzzleDir, eye.Right, ammoForce, pellets, def.FireSound ?? "", shellKey, def.Category == ZWeaponCategory.Shotgun, !autoEject, muzzleScale );

		// Sync clip state
		ply.Inventory.PushSync();
		return true;
	}

	private bool TryPlaceGrenadeTripwire( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		var e = ply.GetEyeTransform();
		var tr1 = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 85f ), ply )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		if ( !tr1.Hit ) return false;

		var startPos = tr1.HitPosition + tr1.Normal * 3f;
		var tr2 = IgnoreSelf( Scene.Trace.Ray( startPos, startPos + tr1.Normal * 180f ), ply )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		if ( !tr2.Hit || tr2.Distance < 16f )
		{
			var sideDir = e.Right.WithZ( 0f ).Normal;
			if ( sideDir.LengthSquared < 0.01f ) sideDir = Vector3.Right;
			tr2 = IgnoreSelf( Scene.Trace.Ray( startPos, startPos + sideDir * 180f ), ply )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		}
		if ( !tr2.Hit || tr2.Distance < 16f ) return false;

		var go = ZThrownGrenade.SpawnTripwire( Scene, def.Id, startPos, tr2.HitPosition, ply.GameObject );
		if ( !go.IsValid() ) return false;
		BroadcastRawSoundRpc( "snd_jack_hmcd_bombrig.wav", startPos, 0.65f, 1f );
		ply.ChatNotice( "Tripwire grenade rigged!", ZNotifyTone.Warn );
		item.StackCount--;
		if ( item.StackCount <= 0 ) ply.Inventory.RemoveItem( item );
		else ply.Inventory.PushSync();
		ply.Inventory.SelectHands();
		NextFireTime = Time.Now + 0.8f;
		return true;
	}

	/// <summary>Progressive hold-to-use loop for Claymore (RMB), BreachCharge, Handcuff Key, Duct Tape, Door Wedge, and Matches (#141, #189).</summary>
	private void TickHoldActions( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool faked )
	{
		if ( faked || def is null || item is null || ZGameManager.Current?.IsAttackLocked == true )
		{
			_holdActionProgress = 0f;
			_holdActionWeaponId = "";
			return;
		}
		if ( ply.Organism.Handcuffed && def.Id != "weapon_handcuffs_key" )
		{
			_holdActionProgress = 0f;
			_holdActionWeaponId = "";
			return;
		}
		if ( _holdActionWeaponId != def.Id )
		{
			_holdActionWeaponId = def.Id;
			_holdActionProgress = 0f;
		}

		var e = ply.GetEyeTransform();
		switch ( def.Id )
		{
			case "weapon_claymore":
				if ( ply.NetInputAttack2 && !item.IedPlanted && Time.Now >= NextFireTime )
				{
					var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 90f ), ply )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
					if ( tr.Hit && tr.Normal.z >= 0.866f )
					{
						_holdActionProgress += Time.Delta;
						if ( Time.Now >= _holdActionNextSfx )
						{
							_holdActionNextSfx = Time.Now + 0.55f;
							BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", tr.HitPosition, 0.4f, 1f );
						}
						if ( _holdActionProgress >= 1.2f )
						{
							_holdActionProgress = 0f;
							var rot = Rotation.FromYaw( e.Rotation.Yaw() );
							var plantedGo = ZPlacedExplosive.Spawn( Scene, def.Id, tr.HitPosition + tr.Normal * 2f, rot, ply.GameObject );
							if ( plantedGo.IsValid() )
							{
								item.IedPlanted = true;
								item.PlantedEntityId = plantedGo.Id;
								BroadcastRawSoundRpc( "snd_jack_hmcd_bombrig.wav", tr.HitPosition, 0.65f, 1f );
								ply.ChatNotice( "Claymore planted! [LMB] clacker detonate, or [E] on mine to enable trip-sensor.", ZNotifyTone.Traitor );
								ply.Inventory.PushSync();
								ply.Inventory.SelectHands();
								NextFireTime = Time.Now + 0.8f;
							}
						}
					}
					else _holdActionProgress = 0f;
				}
				else _holdActionProgress = 0f;
				break;

			case "weapon_breachcharge":
				if ( ply.NetInputAttack1 && Time.Now >= NextFireTime )
				{
					var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 65f ), ply )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
					bool validTarget = tr.Hit && (tr.GameObject?.GetComponentInParent<ZDoor>().IsValid() == true
						|| (tr.Body is not null && tr.Body.BodyType == PhysicsBodyType.Dynamic));
					if ( validTarget )
					{
						_holdActionProgress += Time.Delta;
						if ( Time.Now >= _holdActionNextSfx )
						{
							_holdActionNextSfx = Time.Now + 0.6f;
							BroadcastRawSoundRpc( "snd_jack_hmcd_bombrig.wav", tr.HitPosition, 0.45f, 1.05f );
						}
						if ( _holdActionProgress >= 1.5f )
						{
							_holdActionProgress = 0f;
							var rot = ZBallistics.SafeLookAt( tr.Normal );
							ZPlacedExplosive.Spawn( Scene, def.Id, tr.HitPosition + tr.Normal * 2f, rot, ply.GameObject );
							BroadcastRawSoundRpc( "snd_jack_hmcd_bombrig.wav", tr.HitPosition, 0.7f, 1f );
							ply.ChatNotice( "Breach charge armed! Stand clear.", ZNotifyTone.Warn );
							ply.Inventory.RemoveItem( item );
							ply.Inventory.SelectHands();
							NextFireTime = Time.Now + 0.8f;
						}
					}
					else _holdActionProgress = 0f;
				}
				else _holdActionProgress = 0f;
				break;

			case "weapon_handcuffs_key":
				if ( ply.NetInputAttack1 && Time.Now >= NextFireTime )
				{
					var kOrg = ply.Organism.Handcuffed ? ply.Organism : FindLookedOrganism( ply, 110f );
					if ( kOrg is not null && kOrg.Handcuffed )
					{
						_holdActionProgress += Time.Delta;
						if ( Time.Now >= _holdActionNextSfx )
						{
							_holdActionNextSfx = Time.Now + 0.75f;
							BroadcastRawSoundRpc( "weapons/357/357_reload1.wav", e.Position, 0.6f, Game.Random.Float( 0.95f, 1.05f ) );
						}
						if ( _holdActionProgress >= 1.6f )
						{
							_holdActionProgress = 0f;
							kOrg.Handcuffed = false;
							BroadcastRawSoundRpc( "weapons/357/357_reload1.wav", e.Position, 0.75f, 1.05f );
							bool returnCuffs = kOrg.Player?.Weapons?.CuffedByConsumable == true;
							if ( kOrg.Player?.Weapons.IsValid() == true ) kOrg.Player.Weapons.CuffedByConsumable = false;
							if ( returnCuffs && !ply.Inventory.HasWeapon( "weapon_handcuffs" ) )
							{
								ply.Inventory.Give( "weapon_handcuffs", 0, equip: false );
								ply.ChatNotice( "Unlocked handcuffs (+handcuffs returned).", ZNotifyTone.Good );
							}
							else
							{
								ply.ChatNotice( "Unlocked handcuffs.", ZNotifyTone.Good );
							}
							if ( kOrg != ply.Organism )
								kOrg.Player?.Notify( "Your handcuffs were unlocked!", ZNotifyTone.Good, 3f );
							ply.Inventory.SelectHands();
							NextFireTime = Time.Now + 0.6f;
						}
					}
					else _holdActionProgress = 0f;
				}
				else _holdActionProgress = 0f;
				break;

			case "weapon_ducttape":
				if ( ply.NetInputAttack1 && !ply.NetInputRun && !ply.Organism.LArmAmputated && !ply.Organism.RArmAmputated && item.MedPool > 0f && Time.Now >= NextFireTime )
				{
					var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 60f ), ply )
						.WithoutTags( "effect", "trigger", "pickup" ).Run();
					var door = tr.Hit ? tr.GameObject?.GetComponentInParent<ZDoor>() : null;
					var bridge = tr.Hit ? tr.GameObject?.GetComponentInParent<ZRagdollBridge>() : null;
					if ( door.IsValid() && !door.IsBroken )
					{
						_holdActionProgress += Time.Delta;
						if ( Time.Now >= _holdActionNextSfx )
						{
							_holdActionNextSfx = Time.Now + 0.45f;
							BroadcastRawSoundRpc( $"tape_friction{Game.Random.Int( 1, 3 )}.mp3", tr.HitPosition, 0.65f, 1f );
						}
						if ( _holdActionProgress >= 1.2f )
						{
							_holdActionProgress = 0f;
							door.ApplyTape( 100f );
							BroadcastRawSoundRpc( "snd_jack_hmcd_ducttape.wav", tr.HitPosition, 0.75f, 1f );
							item.MedPool -= 100f;
							ply.ChatNotice( "Taped the door shut!", ZNotifyTone.Good );
							if ( item.MedPool <= 0f ) ply.Inventory.RemoveItem( item );
							else ply.Inventory.PushSync();
							ply.Inventory.SelectHands();
							NextFireTime = Time.Now + 0.6f;
						}
					}
					else if ( bridge.IsValid() && bridge.OwnerPlayer?.Fake.IsValid() == true )
					{
						var backTr = IgnoreSelf( Scene.Trace.Ray( tr.HitPosition, tr.HitPosition + e.Forward * 16f ), ply )
							.IgnoreGameObjectHierarchy( tr.GameObject.Root )
							.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
						if ( backTr.Hit )
						{
							_holdActionProgress += Time.Delta;
							if ( Time.Now >= _holdActionNextSfx )
							{
								_holdActionNextSfx = Time.Now + 0.45f;
								BroadcastRawSoundRpc( $"tape_friction{Game.Random.Int( 1, 3 )}.mp3", tr.HitPosition, 0.65f, 1f );
							}
							if ( _holdActionProgress >= 1.0f )
							{
								_holdActionProgress = 0f;
								ResolveRagdollBodyAndBone( tr, out _, out var tapeBone );
								bridge.OwnerPlayer.Fake.AddDuctTape( 1f, tr.HitPosition, tapeBone );
								BroadcastRawSoundRpc( "snd_jack_hmcd_ducttape.wav", tr.HitPosition, 0.75f, 1f );
								item.MedPool -= 10f;
								ply.ChatNotice( "Taped target limb down.", ZNotifyTone.Warn );
								if ( item.MedPool <= 0f ) ply.Inventory.RemoveItem( item );
								else ply.Inventory.PushSync();
								ply.Inventory.SelectHands();
								NextFireTime = Time.Now + 0.5f;
							}
						}
						else _holdActionProgress = 0f;
					}
					else _holdActionProgress = 0f;
				}
				else _holdActionProgress = 0f;
				break;

			case "weapon_hg_jam":
				if ( ply.NetInputAttack1 && Time.Now >= NextFireTime )
				{
					var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 100f ), ply )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
					ZDoor nearDoor = tr.Hit ? tr.GameObject?.GetComponentInParent<ZDoor>() : null;
					if ( !nearDoor.IsValid() && tr.Hit )
					{
						foreach ( var d in Scene.GetAllComponents<ZDoor>() )
							if ( d.IsValid() && !d.IsBroken && d.WorldPosition.Distance( tr.HitPosition ) <= 65f ) { nearDoor = d; break; }
					}
					if ( tr.Hit && nearDoor.IsValid() && !nearDoor.IsBroken )
					{
						_holdActionProgress += Time.Delta;
						if ( _holdActionProgress >= 1.0f )
						{
							_holdActionProgress = 0f;
							ZDoorWedge.Spawn( Scene, tr.HitPosition + tr.Normal * 1.5f, Rotation.FromYaw( e.Rotation.Yaw() ) );
							ply.ChatNotice( "Wedged & jammed the door!", ZNotifyTone.Good );
							ply.Inventory.RemoveItem( item );
							ply.Inventory.SelectHands();
							NextFireTime = Time.Now + 0.6f;
						}
					}
					else _holdActionProgress = 0f;
				}
				else _holdActionProgress = 0f;
				break;

			default:
				_holdActionProgress = 0f;
				break;
		}
	}

	private void ExtinguishHeldMatch( ZPlayer ply, bool dropOnGround, bool silent )
	{
		if ( !Networking.IsHost || !IsMatchLit ) return;
		float remBurn = Math.Clamp( _matchLitUntil - Time.Now, 2.5f, 6.5f );
		IsMatchLit = false;
		_matchLitUntil = 0f;
		_nextMatchPassiveTick = 0f;
		if ( dropOnGround && ply.IsValid() && Scene.IsValid() )
		{
			var e = ply.GetEyeTransform();
			ZMatchEntity.Spawn( Scene, e.Position + e.Forward * 8f, ply.GetVelocity() * 0.4f + Vector3.Down * 25f, ply.GameObject, burnDuration: remBurn, playStrikeSound: false );
		}
		else if ( !silent && ply.IsValid() )
		{
			BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", ply.GetEyeTransform().Position, 0.35f, 1.25f );
		}
	}

	private void TickActiveMatch( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( !IsMatchLit ) return;
		if ( def?.Id != "weapon_matches" )
		{
			ExtinguishHeldMatch( ply, dropOnGround: false, silent: true );
			return;
		}
		var e = ply.GetEyeTransform();
		bool wet = ZBlastUtil.IsPositionInWater( Scene, e.Position );
		if ( wet || Time.Now >= _matchLitUntil )
		{
			if ( wet )
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( e.Position, ZSounds.SmokeHiss, 0.35f, 1.35f );
			ExtinguishHeldMatch( ply, dropOnGround: false, silent: true );
			if ( item is not null && item.MedPool <= 0f )
			{
				ply.Inventory.RemoveItem( item );
				ply.Inventory.SelectHands();
			}
			return;
		}
		if ( Time.Now >= _nextMatchPassiveTick )
		{
			_nextMatchPassiveTick = Time.Now + 0.25f;
			ZBloodSystem.IgniteGasNear( Scene, e.Position + e.Forward * 24f, 44f, ply.GameObject );
		}
	}

	private bool TryDirectIgniteWithMatch( ZPlayer ply, Transform e )
	{
		var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 75f ), ply )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		var gasPos = tr.Hit ? tr.HitPosition : (e.Position + e.Forward * 50f);
		ZBloodSystem.IgniteGasNear( Scene, gasPos, 58f, ply.GameObject );
		if ( !tr.Hit ) return false;

		var hitGo = tr.GameObject;
		var ep = hitGo?.GetComponentInParent<ZExplosiveProp>();
		if ( ep.IsValid() )
		{
			ep.TakeHit( 18f, ply.GameObject, isBurn: true );
			ZFireZone.Spawn( Scene, tr.HitPosition, 10f, ply.GameObject );
			return true;
		}

		var target = hitGo?.GetComponentInParent<ZPlayer>() ?? hitGo?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( target.IsValid() && target != ply && target.Organism.IsValid() && target.Organism.Alive )
		{
			target.Organism.BurnUntil = MathF.Max( target.Organism.BurnUntil, Time.Now + 4.5f );
			target.Organism.ApplyDamage( new ZDamageRequest { Amount = 6f, Type = ZDamageType.Burn, Position = tr.HitPosition, Origin = e.Position, Attacker = ply.GameObject, WeaponId = "weapon_matches" } );
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( tr.HitPosition, "mount://gmod/sound/ambient/fire/mtov_flame2.wav.vsnd", ZSounds.FireLoop, 0.55f, Game.Random.Float( 0.96f, 1.08f ), 1200f );
			return true;
		}

		var corpse = hitGo?.GetComponentInParent<ZCorpse>();
		if ( corpse.IsValid() )
		{
			ZFireZone.Spawn( Scene, tr.HitPosition, 9f, ply.GameObject );
			return true;
		}

		var door = hitGo?.GetComponentInParent<ZDoor>();
		if ( door.IsValid() && !door.IsMetal && !door.IsBroken )
		{
			ZFireZone.Spawn( Scene, tr.HitPosition, 10f, ply.GameObject );
			return true;
		}

		var lp = hitGo?.GetComponentInParent<ZLootProp>();
		if ( lp.IsValid() && !lp.IsBroken )
		{
			ZFireZone.Spawn( Scene, tr.HitPosition, 10f, ply.GameObject );
			return true;
		}

		if ( ZMatchEntity.IsFlammableSurface( tr.Surface?.ResourceName ) )
		{
			ZFireZone.Spawn( Scene, tr.HitPosition, 10f, ply.GameObject );
			return true;
		}

		return false;
	}

	public void HostReloadOrCycle()
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) return;
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is null || item is null ) return;

		// Hands: RMB + R checks pulse on head/hand bones BEFORE pinning, pins other bodies, unpins, or lowers fists (#164, #108, #236)
		if ( def.Category == ZWeaponCategory.Hands )
		{
			if ( _grabbedBody.IsValid() && !_grabPinned )
			{
				if ( IsCheckPulseBone( _grabbedBone ) && TryCheckPulse( ply ) ) return;
				if ( !IsCheckPulseBone( _grabbedBone ) )
				{
					SetPinnedCarryState( true );
					ply.ChatNotice( "Pinned object in hand (scroll to adjust distance).", ZNotifyTone.Neutral );
					return;
				}
			}
			if ( ply.NetInputAttack2 && TryCheckPulse( ply ) ) return;
			if ( _grabPinned ) { ReleaseGrab(); return; }
			if ( ply.PlayerClass != ZPlayerClassId.HeadcrabZombie )
				FistsRaised = false;
			if ( IsBlocking )
			{
				IsBlocking = false;
				_lastBlockEndTime = Time.Now;
				BroadcastRawSoundRpc( "pwb2/weapons/mac11/draw.wav", ply.GetEyeTransform().Position, 0.35f, 1f );
			}
			return;
		}

		// Pressing [R] unpins a pinned carried object from ANY weapon (#164)
		if ( _grabPinned )
		{
			ReleaseGrab();
			ply.ChatNotice( "Released carried object.", ZNotifyTone.Neutral );
			return;
		}

		// Medicine & tool mode cycling
		if ( def.Id == "weapon_medkit_sh" )
		{
			item.MedMode = (item.MedMode + 1) % 5;
			ply.ChatNotice( $"Medkit: {ZOrganism.MedkitModeName( item.MedMode )}", ZNotifyTone.Info );
			ply.Inventory.PushSync();
			return;
		}
		if ( def.Id == "weapon_bloodbag" )
		{
			item.MedMode = 1 - item.MedMode;
			ply.ChatNotice( item.MedMode == 0 ? $"Blood bag: TRANSFUSE ({ZMath.BloodTypeName( item.BloodBagType )}, {MathF.Round( item.MedPool * 500 )}ml)" : "Blood bag: DRAW BLOOD", ZNotifyTone.Info );
			ply.Inventory.PushSync();
			return;
		}
		if ( def.Id == "weapon_hg_extinguisher" )
		{
			if ( Time.Now < _nextModeToggleAt ) return;
			_nextModeToggleAt = Time.Now + 1.0f;
			item.ModeFlag = 1 - item.ModeFlag;
			BroadcastWeaponAnimRpc( item.ModeFlag == 1 ? "equip" : "holster", 0.5f, false, false, 0.04f );
			ply.ChatNotice( item.ModeFlag == 1 ? "Extinguisher: SPRAY mode" : "Extinguisher: BASH mode", ZNotifyTone.Info );
			ply.Inventory.PushSync();
			return;
		}
		if ( def.Id == "weapon_walkie_talkie" && ply.PlayerData.IsValid() )
		{
			if ( Time.Now < _nextRadioToggleAt ) return;
			_nextRadioToggleAt = Time.Now + 0.5f;
			ply.PlayerData.RadioEnabled = !ply.PlayerData.RadioEnabled;
			BroadcastRawSoundRpc( $"radio/voip_end_transmit_beep_0{Game.Random.Int( 1, 8 )}.wav", ply.GetEyeTransform().Position, 0.6f, 1f );
			ply.ChatNotice( ply.PlayerData.RadioEnabled ? $"Radio ON ({ply.PlayerData.RadioMhz:F1} MHz)" : "Radio OFF", ZNotifyTone.Info );
			return;
		}
		if ( def.Id == "weapon_hg_bugbait" )
		{
			if ( Time.Now < _nextBugbaitSqueezeAt ) return;
			_nextBugbaitSqueezeAt = Time.Now + 2.0f;
			var pos = ply.GetEyeTransform().Position;
			BroadcastRawSoundRpc( "weapons/bugbait/bugbait_squeeze1.wav", pos, 0.7f, Game.Random.Float( 0.95f, 1.08f ) );
			var players = ZPlayer.GetAllInScene( Scene );
			for ( int pi = 0; pi < players.Count; pi++ )
			{
				var bot = players[pi];
				if ( bot.IsValid() && bot.IsBot && bot != ply && bot.WorldPosition.DistanceSquared( pos ) < 512f * 512f && bot.Bot.IsValid() )
					bot.Organism?.AddNaturalAdrenaline( 0.3f );
			}
			ply.ChatNotice( "Squeezed the pheropod!", ZNotifyTone.Info );
			return;
		}
		if ( def.Id == "weapon_grapplinghook" )
		{
			ReleaseGrappleHook( ply, silent: false );
			return;
		}
		if ( def.Category == ZWeaponCategory.Melee )
		{
			// Exact weapon_melee.lua: only weapons with authentic alternate stances toggle on [R] (#108)
			if ( !CanMeleeToggleMode( def.Id ) ) return;
			item.ModeFlag = 1 - item.ModeFlag;
			string modeName = def.Id == "weapon_hammer"
				? (item.ModeFlag == 1 ? "Hammer: CLAW (cut tape / pull nails)" : "Hammer: NAIL / STRIKE")
				: (item.ModeFlag == 1 ? "Stance: Secondary" : "Stance: Primary");
			ply.ChatNotice( modeName, ZNotifyTone.Neutral );
			ply.Inventory.PushSync();
			return;
		}

		if ( def.Category == ZWeaponCategory.Grenade && TryReinsertGrenadePin( ply ) ) return;
		if ( !def.IsFirearm || IsReloading || ShootgunReloadUntil > Time.Now || Time.Now < DeployUntil || IsWeaponSprinting( ply, ignoreAimToShoot: true ) || Time.Now <= _lastShotTime + 0.1f ) return;
		if ( ply.Organism.LArmAmputated || ply.Organism.RArmAmputated ) return;
		if ( ply.Fake?.IsFaked == true && ply.Fake.IsGrabbingLeft ) { ply.ChatNotice( "Release your left hand before reloading!", ZNotifyTone.Neutral ); return; }
		ply.IsRestingBipod = false;

		// Bolt action / pump cycle if spent — includes cycling the final spent casing even when Clip == 0 (#207)
		bool manualCycle = IsManualCycle( def );
		bool openBolt = _curExact?.OpenBolt ?? def.OpenBolt;
		bool hasSpent = _spentCasingInChamber.Contains( item );
		bool needsChamberCycle = manualCycle && def.SupportsChamber && !openBolt && !item.Chambered && (item.Clip > 0 || hasSpent);
		bool needsOpenBoltCycle = manualCycle && (!def.SupportsChamber || openBolt) && (_manualCyclePending.Contains( item ) || hasSpent);
		if ( needsChamberCycle || needsOpenBoltCycle )
		{
			bool canEjectCycleShell = def.Id is not ("weapon_tranquilizer" or "weapon_musket" or "weapon_flintlock");
			bool animOwnsCycleShell = _usingExactFake && HasAnimEventKind( "cycle", "shell" );
			if ( (hasSpent || needsOpenBoltCycle) && canEjectCycleShell && !animOwnsCycleShell )
			{
				string cycShellKey = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
				EjectShellFromWeapon( ply, def, ply.GetEyeTransform().Right, cycShellKey );
				BroadcastEjectShellRpc( cycShellKey, def.Category == ZWeaponCategory.Shotgun, 1f );
			}
			else if ( !canEjectCycleShell )
			{
				SuppressAnimShellUntil = Time.Now + 1.5f;
			}
			if ( needsChamberCycle && item.Clip > 0 ) { item.Clip--; item.Chambered = true; }
			_manualCyclePending.Remove( item );
			_spentCasingInChamber.Remove( item );
			float cycDur = def.Id switch
			{
				"weapon_remington870" or "weapon_remington870_roullet" or "weapon_ks23" => 0.5f,
				"weapon_m98b" => 1.35f,
				"weapon_kar98" or "weapon_mosin" or "weapon_toz106" => 1.5f,
				_ => def.Category == ZWeaponCategory.Shotgun ? 1.0f : 1.2f
			};
			ShootgunReloadUntil = Time.Now + cycDur;
			NextFireTime = Time.Now + cycDur;
			if ( def.Category == ZWeaponCategory.Shotgun )
				ApplyCameraPunchToOwner( ply, ZMath.AngleRand( 0f, -10f ) );
			BroadcastWeaponAnimRpc( "cycle", cycDur, false, false, 0.04f );
			if ( !HasAnimEventSounds( "cycle" ) )
			{
				if ( !string.IsNullOrEmpty( _curExact?.CockSound ) ) BroadcastRawSoundRpc( _curExact.CockSound, ply.GetEyeTransform().Position, 0.7f, 1f );
				else BroadcastSound3DRpc( ZSounds.ShotgunPump, ply.GetEyeTransform().Position, 0.7f, 1f );
			}
			ply.Inventory.PushSync();
			return;
		}

		int effClipSize = ZInventory.GetEffectiveClipSize( item, def );
		int reserve = ply.Inventory.GetAmmo( def.AmmoType );
		int maxCap = effClipSize + (def.SupportsChamber && !openBolt && item.Chambered ? 1 : 0);
		bool isFull = item.Clip + (item.Chambered ? 1 : 0) >= maxCap;
		if ( reserve <= 0 || isFull )
		{
			if ( def.Id == "weapon_revolver357" )
			{
				string inspAnim = Game.Random.Int( 0, 1 ) == 0 ? "inspect1" : "inspect2";
				InspectUntil = Time.Now + 3.0f;
				BroadcastWeaponAnimRpc( inspAnim, 3.0f, false, false, 0.05f );
			}
			if ( reserve <= 0 ) { ply.ChatNotice( "Out of reserve ammunition.", ZNotifyTone.Warn ); return; }
			HostCheckMag();
			return;
		}

		// Exact sv_reload.lua StaminaReloadMul (0.65..1.5)
		var org = ply.Organism;
		float stamMul = Math.Clamp( (2f - org.Stamina / 180f) + (org.Pain / 40f + org.LArm / 3f + org.RArm / 5f) - (1f - Math.Clamp( org.ComputeRecoilMultiplier(), 0.45f, 1.4f )), 0.65f, 1.5f );

		if ( def.ShellReload )
		{
			_shotgunXmEmptyStart = false;
			_shotgunKs23Start = false;
			_shotgunChainCycle = false;
			_shotgunNeedsCycle = (!item.Chambered && def.SupportsChamber && !openBolt) || _manualCyclePending.Contains( item ) || _spentCasingInChamber.Contains( item );

			// Legacy non-fake shotguns (m4super, winchester, sks) use clean 1-shell reload cycle (#207)
			if ( !_usingExactFake )
			{
				_shotgunPhase = 5;
				float legDur = 1.0f * stamMul;
				_shotgunNextAt = Time.Now + legDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.1f;
				BroadcastWeaponAnimRpc( "insert", legDur, false, false, 0.04f );
				return;
			}

			// Mosin: compute mosinEmpty BEFORE returning live chambered round; prevent double/phantom shell ejection (#207, #453 #3/#5)
			if ( def.Id == "weapon_mosin" )
			{
				bool mosinEmpty = item.Clip <= 0;
				bool mosinHadSpent = false;
				if ( item.Clip > 0 && !_spentCasingInChamber.Contains( item ) && !_manualCyclePending.Contains( item ) )
				{
					item.Clip--;
					ply.Inventory.AddAmmo( def.AmmoType, 1 );
					ply.Inventory.PushSync();
				}
				else if ( _spentCasingInChamber.Remove( item ) )
				{
					mosinHadSpent = true;
				}
				_manualCyclePending.Remove( item );
				_shotgunPhase = 1;
				string startKey = mosinEmpty ? "start_empty" : "start";
				float startDur = (mosinEmpty ? 1.0f : 0.75f) * stamMul;
				bool animOwnsStartShell = _usingExactFake && HasAnimEventKind( startKey, "shell" );
				if ( mosinHadSpent && !animOwnsStartShell )
				{
					string mShell = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
					EjectShellFromWeapon( ply, def, ply.GetEyeTransform().Right, mShell );
					BroadcastEjectShellRpc( mShell, false, 1f );
				}
				else if ( !mosinHadSpent )
				{
					SuppressAnimShellUntil = Time.Now + startDur;
				}
				_shotgunNextAt = Time.Now + startDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.5f;
				BroadcastWeaponAnimRpc( startKey, startDur, false, false, 0.05f );
				return;
			}

			// XM-1014 empty start chambers 1 shell at the end of "start_empty" (2.0s; #207)
			if ( def.Id == "weapon_xm1014" && item.Clip + (item.Chambered ? 1 : 0) == 0 )
			{
				_shotgunPhase = 1;
				_shotgunXmEmptyStart = true;
				float startDur = 2.0f * stamMul;
				_shotgunNextAt = Time.Now + startDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.5f;
				BroadcastWeaponAnimRpc( "start_empty", startDur, false, false, 0.05f );
				return;
			}

			// KS-23 "start" directly loads 1 shell at completion (#207)
			if ( def.Id == "weapon_ks23" )
			{
				_shotgunPhase = 1;
				_shotgunKs23Start = true;
				float startDur = 0.9f * stamMul;
				_shotgunNextAt = Time.Now + startDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.5f;
				BroadcastWeaponAnimRpc( "start", startDur, false, false, 0.05f );
				return;
			}

			_shotgunPhase = 1;
			float stdStart = 0.75f * stamMul;
			_shotgunNextAt = Time.Now + stdStart;
			ShootgunReloadUntil = _shotgunNextAt + 0.5f;
			BroadcastWeaponAnimRpc( "start", stdStart, false, false, 0.05f );
			return;
		}

		bool tactical = (item.Clip + (item.Chambered ? 1 : 0)) > 0;
		float baseRel = _curExact?.ReloadTime > 0.2f ? _curExact.ReloadTime : def.ReloadTime;
		float dur = baseRel * stamMul * (tactical ? (2f / 3f) : 1f);
		IsReloading = true;
		ReloadDuration = dur;
		ReloadWasEmpty = !tactical;
		ReloadFinishTime = Time.Now + dur;
		_revolverDumpedThisReload = false;
		_doubleBarrelEjectedThisReload = false;
		ResetReloadTrackers();
		BroadcastWeaponAnimRpc( tactical ? "reload" : "reload_empty", dur, false, false, 0.06f );
		if ( !HasTimedReloadSounds() )
		{
			if ( !string.IsNullOrEmpty( _curAsset?.ReloadSound ) )
				BroadcastRawSoundRpc( _curAsset.ReloadSound, ply.GetEyeTransform().Position, 0.72f, 1f );
			else
				BroadcastSound3DRpc( def.Category is ZWeaponCategory.Pistol or ZWeaponCategory.SMG ? ZSounds.PistolMagOut : ZSounds.M4MagOut, ply.GetEyeTransform().Position, 0.7f, 1f );
		}
	}

	private void TickShotgunReload( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( _shotgunPhase == 0 ) return;
		if ( def is null || item is null || !def.ShellReload ) { _shotgunPhase = 0; ShootgunReloadUntil = 0f; return; }
		if ( Time.Now < _shotgunNextAt ) return;
		var org = ply.Organism;
		float stamMul = Math.Clamp( (2f - org.Stamina / 180f) + (org.Pain / 40f + org.LArm / 3f + org.RArm / 5f) - (1f - Math.Clamp( org.ComputeRecoilMultiplier(), 0.45f, 1.4f )), 0.65f, 1.5f );
		int effClipSize = ZInventory.GetEffectiveClipSize( item, def );

		if ( _shotgunPhase == 1 )
		{
			bool loadedInPhase1 = false;
			if ( _shotgunXmEmptyStart )
			{
				_shotgunXmEmptyStart = false;
				loadedInPhase1 = true;
				int took = ply.Inventory.TakeAmmo( def.AmmoType, 1 );
				if ( took > 0 )
				{
					item.Chambered = true;
					_shotgunNeedsCycle = false;
					_spentCasingInChamber.Remove( item );
					_manualCyclePending.Remove( item );
					ply.Inventory.PushSync();
				}
			}
			else if ( _shotgunKs23Start )
			{
				_shotgunKs23Start = false;
				loadedInPhase1 = true;
				int took = ply.Inventory.TakeAmmo( def.AmmoType, 1 );
				if ( took > 0 )
				{
					item.Clip += took;
					ply.Inventory.PushSync();
				}
			}

			// Single-tapping [R] on KS-23 or empty XM-1014 loads 1 shell; holding [R] continues into insert (#439 #7)
			if ( item.Clip < effClipSize && ply.Inventory.GetAmmo( def.AmmoType ) > 0 && !ply.NetInputAttack1 && (!loadedInPhase1 || _reloadHeld || ply.IsBot) )
			{
				_shotgunPhase = 2;
				float insDur = 0.72f * stamMul;
				_shotgunNextAt = Time.Now + insDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.3f;
				BroadcastWeaponAnimRpc( "insert", insDur, false, false, 0.03f );
			}
			else
			{
				BeginShotgunReloadFinish( ply, def, item, stamMul );
			}
		}
		else if ( _shotgunPhase == 2 )
		{
			int took = ply.Inventory.TakeAmmo( def.AmmoType, 1 );
			item.Clip += took;
			if ( !HasAnimEventSounds( "insert" ) )
			{
				if ( !string.IsNullOrEmpty( _curExact?.ReloadSound ) )
					BroadcastRawSoundRpc( _curExact.ReloadSound, ply.GetEyeTransform().Position, 0.7f, Game.Random.Float( 0.96f, 1.04f ) );
				else
					BroadcastSound3DRpc( ZSounds.RevolverInsert, ply.GetEyeTransform().Position, 0.7f, Game.Random.Float( 0.96f, 1.04f ) );
			}
			ply.Inventory.PushSync();

			// Exact sv_reload.lua: holding [R] (or bot) continues loading; releasing [R] or pressing LMB finishes cleanly (#207)
			if ( item.Clip < effClipSize && ply.Inventory.GetAmmo( def.AmmoType ) > 0 && !ply.NetInputAttack1 && (_reloadHeld || ply.IsBot) )
			{
				float insDur = 0.68f * stamMul;
				_shotgunNextAt = Time.Now + insDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.3f;
				BroadcastWeaponAnimRpc( "insert", insDur, false, false, 0.02f );
			}
			else
			{
				BeginShotgunReloadFinish( ply, def, item, stamMul );
			}
		}
		else if ( _shotgunPhase == 3 )
		{
			if ( _shotgunChainCycle )
			{
				_shotgunChainCycle = false;
				_shotgunPhase = 4;
				float cycDur = 0.5f * stamMul;
				_shotgunNextAt = Time.Now + cycDur;
				ShootgunReloadUntil = _shotgunNextAt;
				if ( item.Clip > 0 && def.SupportsChamber && !item.Chambered )
				{
					item.Clip--;
					item.Chambered = true;
				}
				_manualCyclePending.Remove( item );
				_spentCasingInChamber.Remove( item );
				BroadcastWeaponAnimRpc( "cycle", cycDur, false, false, 0.04f );
				if ( !HasAnimEventSounds( "cycle" ) )
				{
					if ( !string.IsNullOrEmpty( _curExact?.CockSound ) ) BroadcastRawSoundRpc( _curExact.CockSound, ply.GetEyeTransform().Position, 0.7f, 1f );
					else BroadcastSound3DRpc( ZSounds.ShotgunPump, ply.GetEyeTransform().Position, 0.7f, 1f );
				}
				ply.Inventory.PushSync();
			}
			else
			{
				_shotgunPhase = 0;
				ShootgunReloadUntil = 0f;
				NextFireTime = MathF.Max( NextFireTime, Time.Now + 0.1f );
				BroadcastWeaponAnimRpc( "idle", 0f, true, false, 0.06f );
			}
		}
		else if ( _shotgunPhase == 4 )
		{
			_shotgunPhase = 0;
			ShootgunReloadUntil = 0f;
			NextFireTime = MathF.Max( NextFireTime, Time.Now + 0.1f );
			BroadcastWeaponAnimRpc( "idle", 0f, true, false, 0.06f );
		}
		else if ( _shotgunPhase == 5 )
		{
			// Legacy non-fake 1-shell reload cycle (m4super, winchester, sks; #207)
			int took = ply.Inventory.TakeAmmo( def.AmmoType, 1 );
			item.Clip += took;
			if ( _shotgunNeedsCycle && item.Clip > 0 )
			{
				if ( def.SupportsChamber && !(_curExact?.OpenBolt ?? def.OpenBolt) && !item.Chambered )
				{
					item.Clip--;
					item.Chambered = true;
				}
				_shotgunNeedsCycle = false;
				_manualCyclePending.Remove( item );
				_spentCasingInChamber.Remove( item );
			}
			if ( !string.IsNullOrEmpty( _curExact?.ReloadSound ) )
				BroadcastRawSoundRpc( _curExact.ReloadSound, ply.GetEyeTransform().Position, 0.7f, Game.Random.Float( 0.96f, 1.04f ) );
			else
				BroadcastSound3DRpc( ZSounds.RevolverInsert, ply.GetEyeTransform().Position, 0.7f, 1f );
			ply.Inventory.PushSync();

			if ( (_reloadHeld || ply.IsBot) && item.Clip < effClipSize && ply.Inventory.GetAmmo( def.AmmoType ) > 0 && !ply.NetInputAttack1 )
			{
				float legDur = 0.95f * stamMul;
				_shotgunNextAt = Time.Now + legDur;
				ShootgunReloadUntil = _shotgunNextAt + 0.1f;
				BroadcastWeaponAnimRpc( "insert", legDur, false, false, 0.03f );
			}
			else
			{
				_shotgunPhase = 0;
				ShootgunReloadUntil = 0f;
				NextFireTime = MathF.Max( NextFireTime, Time.Now + 0.1f );
				BroadcastWeaponAnimRpc( "idle", 0f, true, false, 0.06f );
			}
		}
	}

	private void BeginShotgunReloadFinish( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, float stamMul )
	{
		_shotgunPhase = 3;
		float finDur = 0.65f * stamMul;
		_shotgunNextAt = Time.Now + finDur;
		ShootgunReloadUntil = _shotgunNextAt;
		bool chainCycle = _shotgunNeedsCycle && item.Clip > 0 && def.Id is "weapon_remington870" or "weapon_remington870_roullet" or "weapon_spas12" or "weapon_ks23";
		_shotgunChainCycle = chainCycle;
		if ( _shotgunNeedsCycle && item.Clip > 0 && !chainCycle )
		{
			if ( def.SupportsChamber && !(_curExact?.OpenBolt ?? def.OpenBolt) && !item.Chambered )
			{
				item.Clip--;
				item.Chambered = true;
			}
			_manualCyclePending.Remove( item );
			_spentCasingInChamber.Remove( item );
			if ( !HasAnimEventSounds( "finish_empty" ) )
			{
				if ( !string.IsNullOrEmpty( _curExact?.CockSound ) ) BroadcastRawSoundRpc( _curExact.CockSound, ply.GetEyeTransform().Position, 0.7f, 1f );
				else BroadcastSound3DRpc( ZSounds.ShotgunPump, ply.GetEyeTransform().Position, 0.7f, 1f );
			}
			ply.Inventory.PushSync();
		}
		string finAnim = _shotgunNeedsCycle ? "finish_empty" : "finish";
		BroadcastWeaponAnimRpc( finAnim, finDur, false, false, 0.04f );
	}

	private void CompleteReload( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		IsReloading = false;
		NextFireTime = MathF.Max( NextFireTime, Time.Now + 0.1f ); // Exact sv_reload.lua 0.1s ReloadCooldown (#207)
		if ( def is null || item is null || !def.IsFirearm ) return;

		_manualCyclePending.Remove( item );
		_spentCasingInChamber.Remove( item );
		int effClipSize = ZInventory.GetEffectiveClipSize( item, def );
		bool openBolt = _curExact?.OpenBolt ?? def.OpenBolt;
		bool hasTimedSfx = HasTimedReloadSounds();

		if ( def.IsRevolver && def.Id != "weapon_osapb" )
		{
			// Eject spent (-1) casings only if not already mid-reload dumped in HostTick (#207)
			if ( !_revolverDumpedThisReload && item.Drum is not null )
			{
				string revShell = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
				for ( int i = 0; i < item.Drum.Length; i++ )
				{
					if ( item.Drum[i] == -1 )
					{
						EjectShellFromWeapon( ply, def, Vector3.Down * 0.1f + ZMath.VectorRand( -0.15f, 0.15f ), revShell, 0.15f );
						BroadcastEjectShellRpc( revShell, false, 0.15f );
					}
				}
			}
			_revolverDumpedThisReload = false;
			int drumLen = Math.Clamp( effClipSize > 0 ? effClipSize : 6, 1, 6 );
			int need = Math.Max( 0, drumLen - item.Clip );
			int took = ply.Inventory.TakeAmmo( def.AmmoType, need );
			item.Clip += took;
			item.Drum = new int[drumLen];
			for ( int i = 0; i < drumLen; i++ ) item.Drum[i] = i < item.Clip ? 1 : 0;
			item.DrumRolled = false;
			if ( !hasTimedSfx )
				BroadcastSound3DRpc( ZSounds.RevolverClose, ply.GetEyeTransform().Position, 0.75f, 1f );
		}
		else
		{
			if ( def.Id is "weapon_doublebarrel" or "weapon_doublebarrel_short" )
			{
				if ( !_doubleBarrelEjectedThisReload && _doubleBarrelShots.TryGetValue( item, out int dbEndShots ) && dbEndShots > 0 )
				{
					string dbShell = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
					for ( int i = 0; i < dbEndShots; i++ )
					{
						EjectShellFromWeapon( ply, def, -ply.GetEyeTransform().Forward * 0.45f + Vector3.Up * 0.25f, dbShell, 0.45f );
						BroadcastEjectShellRpc( dbShell, true, 0.45f );
					}
				}
				_doubleBarrelShots.Remove( item );
				_doubleBarrelEjectedThisReload = false;
			}
			int need = Math.Max( 0, effClipSize - item.Clip );
			int took = ply.Inventory.TakeAmmo( def.AmmoType, need );
			item.Clip += took;
			if ( def.SupportsChamber && !openBolt && !item.Chambered && item.Clip > 0 )
			{
				item.Clip--;
				item.Chambered = true;
			}
			if ( !hasTimedSfx )
				BroadcastSound3DRpc( def.Category is ZWeaponCategory.Pistol or ZWeaponCategory.SMG ? ZSounds.PistolMagIn : ZSounds.M4MagIn, ply.GetEyeTransform().Position, 0.75f, 1f );

			// Exact weapon_toz106.lua: post-dry-reload chains 1.5s "cycle" with noeject=true (suppress AnimEvents phantom shell; #207, #453 #3)
			if ( def.Id == "weapon_toz106" && ReloadWasEmpty && (item.Clip > 0 || item.Chambered) )
			{
				ShootgunReloadUntil = Time.Now + 1.5f;
				NextFireTime = Time.Now + 1.5f;
				SuppressAnimShellUntil = Time.Now + 1.5f;
				BroadcastWeaponAnimRpc( "cycle", 1.5f, false, false, 0.04f );
			}
		}
		ply.Inventory.PushSync();
	}

	private void Server_RequestToggleRevolverSlot( int slot )
	{
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) return;
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is null || item is null || !def.IsRevolver || def.Id == "weapon_osapb" || IsReloading ) return;
		int effClipSize = ZInventory.GetEffectiveClipSize( item, def );
		int drumLen = Math.Clamp( effClipSize > 0 ? effClipSize : 6, 1, 6 );
		if ( slot < 0 || slot >= drumLen ) return;

		if ( item.Drum is null || item.Drum.Length != drumLen )
		{
			item.Drum = new int[drumLen];
			for ( int i = 0; i < drumLen; i++ ) item.Drum[i] = i < item.Clip ? 1 : 0;
		}
		var pos = ply.GetEyeTransform().Position;
		if ( item.Drum[slot] == 1 )
		{
			item.Drum[slot] = 0;
			item.Clip = Math.Max( 0, item.Clip - 1 );
			ply.Inventory.AddAmmo( def.AmmoType, 1 );
			BroadcastRawSoundRpc( "weapons/usp_match/usp_match_magout.wav", pos, 0.65f, 1.05f );
		}
		else if ( item.Drum[slot] == -1 )
		{
			item.Drum[slot] = 0;
			string revShell = !string.IsNullOrEmpty( _curExact?.CustomShell ) ? _curExact.CustomShell : (def.AmmoType ?? "");
			EjectShellFromWeapon( ply, def, Vector3.Down * 0.1f, revShell, 0.15f );
			BroadcastEjectShellRpc( revShell, false, 0.15f );
			BroadcastRawSoundRpc( "weapons/usp_match/usp_match_magout.wav", pos, 0.6f, 1.1f );
		}
		else if ( ply.Inventory.TakeAmmo( def.AmmoType, 1 ) > 0 )
		{
			item.Drum[slot] = 1;
			item.Clip++;
			BroadcastRawSoundRpc( "weapons/usp_match/usp_match_magin.wav", pos, 0.65f, 1.05f );
		}
		else
		{
			ply.ChatNotice( "Out of reserve ammunition.", ZNotifyTone.Warn );
			return;
		}
		item.DrumRolled = false;
		ply.Inventory.PushSync();
	}

	public void HostCycleFireMode()
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		var def = ply?.Inventory?.ActiveDef;
		var item = ply?.Inventory?.ActiveItem;
		if ( def is null || item is null || !def.IsFirearm ) return;

		item.FireMode = item.FireMode switch
		{
			ZFireMode.Safe => ZFireMode.Semi,
			ZFireMode.Semi => def.Id == "weapon_m16a2" ? ZFireMode.Burst : (def.SupportsAuto ? ZFireMode.Auto : ZFireMode.Safe),
			ZFireMode.Burst => def.Id == "weapon_m16a2" ? ZFireMode.Safe : (def.SupportsAuto ? ZFireMode.Auto : ZFireMode.Safe),
			_ => ZFireMode.Safe
		};
		BroadcastRawSoundRpc( "weapons/ump45/ump45_fireselect.wav", ply.GetEyeTransform().Position, 0.55f, 1f );
		ply.ChatNotice( $"Fire mode: {item.FireMode.ToString().ToUpper()}", ZNotifyTone.Neutral );
		ply.Inventory.PushSync();
	}

	public void HostCheckMag()
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		var def = ply?.Inventory?.ActiveDef;
		var item = ply?.Inventory?.ActiveItem;
		if ( def is null || item is null || !def.IsFirearm ) return;

		// Exact cl_hud.lua / sv_reload.lua: InspectUntil = +5s, exact MagCheckPhrase, raw shells for ShellReload, no fake clank (#207)
		InspectUntil = Time.Now + 5f;
		int effClipSize = ZInventory.GetEffectiveClipSize( item, def );
		bool openBolt = _curExact?.OpenBolt ?? def.OpenBolt;
		string phrase = ZMath.MagCheckPhrase( item.Clip, effClipSize, item.Chambered, openBolt );
		int bars = effClipSize > 0 ? (int)MathF.Ceiling( (float)item.Clip / effClipSize * 7f ) : 0;
		int reserve = ply.Inventory.GetAmmo( def.AmmoType );
		int spare = def.ShellReload ? reserve : (effClipSize > 0 ? (int)MathF.Ceiling( (float)reserve / effClipSize ) : 0);
		if ( ply.IsLocalHuman ) ShowMagCheckLocal( phrase, bars, spare );
		else ShowMagCheckRpc( phrase, bars, spare );
	}


	public void HostToggleSuicide()
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub || ply.Organism.Handcuffed || IsReloading ) return;
		var def = ply.Inventory?.ActiveDef;
		var item = ply.Inventory?.ActiveItem;
		if ( def is null || !def.CanSuicide ) return;
		if ( def.IsFirearm && !IsPistolHold( def, _rigExact ) && item?.Suppressed == true )
		{
			ply.Notify( "Barrel with suppressor is too long to reach.", ZNotifyTone.Neutral, 2.5f );
			return;
		}
		IsSuiciding = !IsSuiciding;
		if ( IsSuiciding ) SuicideStartTime = Time.Now;
		ply.ChatNotice( IsSuiciding ? "Press [LMB] to end it..." : "Lowered weapon.", ZNotifyTone.Danger );
	}

	// HandleHandsPrimary / HandleHandsSecondary moved to ZWeaponController.Combat.cs

	private bool TryCheckPulse( ZPlayer ply )
	{
		var e = ply.GetEyeTransform();
		var tr = Scene.Trace.Sphere( 8f, e.Position, e.Position + e.Forward * 78f )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "effect", "trigger" ).Run();
		if ( !tr.Hit ) return false;

		var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
		if ( bridge.IsValid() && bridge.OwnerPlayer?.Organism is { } targetOrg )
		{
			// Exact weapon_hands_sh.lua: check CantCheckPulse on thick armor (#236)
			if ( targetOrg.CantCheckPulse )
			{
				ply.Notify( "The armor is too thick to feel the pulse.", ZNotifyTone.Neutral, 3f );
				return true;
			}
			targetOrg.SetPulseChecker( ply );
			ply.ChatNotice( targetOrg.BuildForensicReport(), ZNotifyTone.Info );
			return true;
		}
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( corpse.IsValid() )
		{
			ply.ChatNotice( corpse.GetForensicText(), ZNotifyTone.Info );
			return true;
		}
		return false;
	}

	private void ReleaseGrab()
	{
		_grabbedBody = null;
		_grabbedRoot = null;
		_grabbedBone = "";
		SetPinnedCarryState( false );
	}

	// PerformMelee moved to ZWeaponController.Combat.cs

	// ---- MEDICINE ----
	private void UseMedicine( ZPlayer ply, ZWeaponItem item, ZOrganism target )
	{
		if ( target.ApplyMedicalItem( item, ply, out var msg ) )
		{
			var itemDef = ZWeaponDatabase.Get( item.WeaponId );
			ply.ChatNotice( msg, ZNotifyTone.Good );
			if ( target != ply.Organism )
				target.Player?.ChatNotice( $"{ply.RpName} treated you: {msg}", ZNotifyTone.Good );
			if ( item.IsDepletedMedicine() ) ply.Inventory.RemoveItem( item );
			else ply.Inventory.PushSync();
			if ( itemDef?.Category != ZWeaponCategory.Medicine )
				ply.Inventory.SelectHands();
		}
		else if ( !string.IsNullOrEmpty( msg ) )
		{
			ply.ChatNotice( msg, ZNotifyTone.Neutral );
		}
	}

	private ZOrganism FindLookedOrganism( ZPlayer ply, float range )
	{
		var e = ply.GetEyeTransform();
		var tr = IgnoreSelf( Scene.Trace.Sphere( 8f, e.Position, e.Position + e.Forward * range ), ply )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		if ( !tr.Hit ) return null;
		var other = tr.GameObject?.GetComponentInParent<ZPlayer>() ?? tr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		return other is not null && other != ply ? other.Organism : null;
	}

	// ---- GRENADES ----
	private float GetGrenadeFuse( string id ) => id switch
	{
		"weapon_hg_f1_tpik" or "weapon_hg_hl2nade_tpik" => 3.0f,
		"weapon_hg_grenade_tpik" => 5.0f,
		"weapon_hg_rgd_tpik" => 4.0f,
		"weapon_hg_type59_tpik" => 3.8f,
		"weapon_hg_pipebomb_tpik" => _armedPipebombFuse > 0.1f ? _armedPipebombFuse : 4.0f,
		"weapon_hg_flashbang_tpik" => 2.5f,
		"weapon_hg_smokenade_tpik" => 1.0f,
		_ => 4.0f
	};

	private void ShatterMolotovInHand( ZPlayer ply )
	{
		var item = _armedGrenadeItem ?? ply?.Inventory?.ActiveItem;
		IsCookingGrenade = false;
		ResetGrenadeState();
		if ( !ply.IsValid() || !ply.Inventory.IsValid() ) return;
		var e = ply.GetEyeTransform();
		var pos = e.Position + e.Forward * 14f;
		BroadcastRawSoundRpc( "weapons/molotov/molotov_detonate.wav", pos, 0.95f, 1f );
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastPrefabFxRpc( ZModels.FxFlameBurst, pos, Rotation.Identity, 1.5f, 1.2f, Guid.Empty );
		ZFireZone.Spawn( Scene, pos, 20f, ply.GameObject );
		for ( int i = 0; i < 4; i++ )
			ZFireZone.Spawn( Scene, pos + ZMath.VectorRand( -55f, 55f ).WithZ( 4f ), 16f, ply.GameObject );
		if ( ply.Organism.IsValid() && ply.Organism.Alive )
		{
			ply.Organism.BurnUntil = MathF.Max( ply.Organism.BurnUntil, Time.Now + 6f );
			ply.Organism.ApplyDamage( new ZDamageRequest { Amount = 18f, Type = ZDamageType.Burn, Position = pos, Attacker = ply.GameObject, WeaponId = "weapon_hg_molotov_tpik" } );
		}
		if ( item is not null && ply.Inventory.Items.Contains( item ) )
		{
			item.StackCount--;
			if ( item.StackCount <= 0 ) ply.Inventory.RemoveItem( item );
			else ply.Inventory.PushSync();
			ply.Inventory.SelectHands();
		}
	}

	private void ThrowCookedGrenade( ZPlayer ply, float speed, bool switchToHands = true )
	{
		var armedItem = _armedGrenadeItem;
		string armedId = _armedGrenadeId;
		string widEarly = !string.IsNullOrEmpty( armedId ) ? armedId : (ply?.Inventory?.ActiveWeaponId ?? "");
		if ( !GrenadeSpoonReleased && !IsNoSpoonGrenade( widEarly ) && widEarly is not ("weapon_hg_snowball" or "weapon_hg_bugbait") && ply.IsValid() )
			ReleaseGrenadeSpoon( ply, widEarly );

		bool wasCooking = IsCookingGrenade || GrenadeSpoonReleased;
		bool low = GrenadeLowThrow;
		float rolledFuse = GetGrenadeFuse( widEarly );
		IsCookingGrenade = false;
		ResetGrenadeState();
		if ( !ply.IsValid() || !ply.Inventory.IsValid() ) return;

		var item = armedItem ?? ply.Inventory.ActiveItem;
		string wid = !string.IsNullOrEmpty( armedId ) ? armedId : (item?.WeaponId ?? "");
		var def = ZWeaponDatabase.Get( wid );
		if ( item is null || def is null || def.Category != ZWeaponCategory.Grenade ) return;
		if ( !ply.Inventory.Items.Contains( item ) ) return;

		float elapsed = wasCooking ? (Time.Now - CookStartTime) : 0f;
		float remFuse = Math.Max( 0.05f, rolledFuse - elapsed );
		var e = ply.GetEyeTransform();
		var ownVel = ply.GetVelocity();
		if ( ply.Controller?.IsOnGround == true ) ownVel *= 0.5f;

		// Anti-wall-clip spawn trace so grenades don't spawn behind thin walls
		var desiredSpawn = e.Position + e.Forward * 20f + e.Right * 4f + (low ? Vector3.Down * 6f : Vector3.Zero);
		var wallTr = IgnoreSelf( Scene.Trace.Ray( e.Position, desiredSpawn ), ply )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		var spawnPos = wallTr.Hit ? (wallTr.HitPosition - e.Forward * 4f) : desiredSpawn;

		ZThrownGrenade.Spawn( Scene, def.Id, spawnPos, e.Forward * speed + ownVel, remFuse, ply.GameObject );
		if ( speed > 10f )
		{
			NextFireTime = Time.Now + 0.55f;
			BroadcastWeaponAnimRpc( low ? "lowthrow" : "throw", 0.55f, false, false, 0.03f );
			ply.BroadcastGestureAnimRpc( "range_grenade" );
			string throwSfx = IsNoSpoonGrenade( def.Id ) ? "weapons/molotov/handling/molotov_throw_burning.wav" : "weapons/m67/m67_throw_01.wav";
			BroadcastRawSoundRpc( throwSfx, e.Position, 0.72f, Game.Random.Float( 0.95f, 1.05f ) );
			ApplyCameraPunchToOwner( ply, new Angles( 3f, 0f, 0f ) );
		}

		item.StackCount--;
		if ( speed > 10f )
		{
			if ( item.StackCount > 0 )
				ply.Inventory.PushSync();
			// Defer removal/hands-switch ~0.42s so 1P & 3P throw follow-through plays visibly (#444 #3, #445 #3)
			GrenadeShowBody = false;
			_pendingRemoveGrenadeItem = item;
			_pendingRemoveGrenadeAt = Time.Now + 0.42f;
			_pendingSwitchToHandsAfterGrenade = switchToHands;
		}
		else
		{
			if ( item.StackCount <= 0 ) ply.Inventory.RemoveItem( item );
			else ply.Inventory.PushSync();
			if ( switchToHands ) ply.Inventory.SelectHands();
		}
	}

	// ---- EXPLOSIVES ----
	private void UseExplosiveWeapon( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool secondary )
	{
		var e = ply.GetEyeTransform();
		if ( def.Id == "weapon_claymore" )
		{
			if ( !item.IedPlanted )
			{
				if ( !secondary )
					ply.ChatNotice( "Hold [RMB] while looking at the floor to plant the Claymore.", ZNotifyTone.Neutral );
				return; // Planting handled progressively in TickHoldActions on RMB hold (#141)
			}
			if ( secondary ) return;
			var planted = Scene.Directory.FindByGuid( item.PlantedEntityId )?.GetComponent<ZPlacedExplosive>();
			if ( planted.IsValid() )
			{
				BroadcastRawSoundRpc( "weapons/tfa_ins2/mp5a4/mp5k_boltback.wav", e.Position, 0.7f, 1f );
				planted.TriggerDetonate( ply.GameObject );
				_pendingRemoteDetAt = Time.Now + 0.5f;
				_pendingRemoteDetId = item.PlantedEntityId;
				_pendingRemoteDetItem = item;
				ply.ChatNotice( "Claymore clacker triggered!", ZNotifyTone.Traitor );
				ply.Inventory.SelectHands();
			}
			else
			{
				ply.Inventory.RemoveItem( item );
				ply.Inventory.SelectHands();
			}
			return;
		}

		if ( def.Id == "weapon_traitor_ied" )
		{
			if ( item.IedPlanted )
			{
				if ( secondary ) return;
				if ( Time.Now < _iedPlantUntil )
				{
					ply.ChatNotice( "Arming detonator...", ZNotifyTone.Neutral );
					return;
				}
				var planted = Scene.Directory.FindByGuid( item.PlantedEntityId )?.GetComponent<ZPlacedExplosive>();
				if ( planted.IsValid() )
				{
					BroadcastRawSoundRpc( $"keypad{Game.Random.Int( 1, 3 )}.mp3", e.Position, 0.72f, 1f );
					planted.TriggerDetonate( ply.GameObject );
					_pendingRemoteDetAt = Time.Now + 0.6f;
					_pendingRemoteDetId = item.PlantedEntityId;
					_pendingRemoteDetItem = item;
					ply.ChatNotice( "Dialing IED detonator...", ZNotifyTone.Traitor );
					ply.Inventory.SelectHands();
				}
				else
				{
					ply.Inventory.RemoveItem( item );
					ply.Inventory.SelectHands();
				}
				return;
			}

			// Plant IED: LMB rigs a dynamic prop (with shrapnel/fire payload), RMB drops standalone box (#141, #262)
			var iedTr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 85f ), ply )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			if ( !iedTr.Hit ) { ply.ChatNotice( "Aim at a prop [LMB] or surface [RMB] to plant IED.", ZNotifyTone.Neutral ); return; }

			GameObject iedGo = null;
			if ( !secondary && iedTr.Body is not null && iedTr.Body.BodyType == PhysicsBodyType.Dynamic && iedTr.GameObject.IsValid() )
			{
				var payload = ZIedPayloadKind.Standard;
				string propName = (iedTr.GameObject.Name ?? "").ToLowerInvariant();
				string mdlName = (iedTr.GameObject.GetComponentInParent<ModelRenderer>()?.Model?.ResourceName ?? "").ToLowerInvariant();
				if ( iedTr.GameObject.GetComponentInParent<ZExplosiveProp>().IsValid() || propName.Contains( "gas" ) || propName.Contains( "fuel" ) || propName.Contains( "barrel" ) || mdlName.Contains( "oildrum" ) || mdlName.Contains( "gascan" ) )
					payload = ZIedPayloadKind.Fire;
				else if ( propName.Contains( "metal" ) || propName.Contains( "ammo" ) || propName.Contains( "can" ) || mdlName.Contains( "metal" ) )
					payload = ZIedPayloadKind.Shrapnel;
				iedGo = ZPlacedExplosive.SpawnRigged( Scene, iedTr.GameObject, payload, ply.GameObject );
			}
			else
			{
				var rot = ZBallistics.SafeLookAt( iedTr.Normal );
				iedGo = ZPlacedExplosive.Spawn( Scene, def.Id, iedTr.HitPosition + iedTr.Normal * 3f, rot, ply.GameObject );
			}
			if ( iedGo.IsValid() )
			{
				item.IedPlanted = true;
				item.PlantedEntityId = iedGo.Id;
				_iedPlantUntil = Time.Now + 2.0f;
				BroadcastRawSoundRpc( "snd_jack_hmcd_bombrig.wav", iedTr.HitPosition, 0.72f, 1f );
				ply.ChatNotice( "IED rigged! Press [LMB] to dial & detonate remotely.", ZNotifyTone.Traitor );
				ply.Inventory.PushSync();
				ply.Inventory.SelectHands();
			}
			return;
		}

		if ( def.Id == "weapon_breachcharge" )
		{
			if ( !secondary )
				ply.ChatNotice( "Hold [LMB] close to a door or prop (<= 65 HU) to plant breach charge.", ZNotifyTone.Neutral );
			return; // Handled progressively in TickHoldActions (#141)
		}

		// SLAM mine: LMB-only within 80 HU rejecting players/ragdolls (#141)
		if ( secondary ) return;
		var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 80f ), ply )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		if ( !tr.Hit ) { ply.ChatNotice( "Aim at a nearby surface (<= 80 HU) to plant.", ZNotifyTone.Neutral ); return; }

		var slamRot = ZBallistics.SafeLookAt( tr.Normal );
		ZPlacedExplosive.Spawn( Scene, def.Id, tr.HitPosition + tr.Normal * 2.5f, slamRot, ply.GameObject );
		BroadcastRawSoundRpc( "snd_jack_hmcd_bombrig.wav", tr.HitPosition, 0.65f, 1f );
		ply.ChatNotice( $"{def.Name} armed!", ZNotifyTone.Warn );
		ply.Inventory.RemoveItem( item );
		ply.Inventory.SelectHands();
	}

	private static readonly HashSet<string> CurareExtraIds = new( StringComparer.OrdinalIgnoreCase )
	{
		"weapon_bandage_sh", "weapon_bigbandage_sh", "weapon_medkit_sh", "weapon_morphine", "weapon_fentanyl", "weapon_adrenaline",
		"weapon_bloodbag", "weapon_painkillers", "weapon_painkillers_tpik", "weapon_betablock", "weapon_mannitol", "weapon_naloxone",
		"weapon_tourniquet", "weapon_needle", "weapon_ducttape", "weapon_hg_shuriken", "weapon_hg_bottle",
		"weapon_hg_mug", "weapon_hg_glassshard", "weapon_hg_glassshard_taped"
	};

	private static readonly HashSet<string> KcnSpikableIds = new( StringComparer.OrdinalIgnoreCase )
	{
		"weapon_bandage_sh", "weapon_bigbandage_sh", "weapon_medkit_sh", "weapon_morphine", "weapon_fentanyl", "weapon_adrenaline",
		"weapon_bloodbag", "weapon_painkillers", "weapon_painkillers_tpik", "weapon_betablock", "weapon_mannitol", "weapon_naloxone",
		"weapon_thiamine", "weapon_fury13", "weapon_fury16", "weapon_pluviska",
		"weapon_bigconsumable_tpik", "weapon_smallconsumable_tpik", "weapon_hg_mug"
	};

	// ---- TRAITOR ITEMS ----
	private void UseTraitorItem( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool secondary )
	{
		var e = ply.GetEyeTransform();
		switch ( def.Id )
		{
			case "weapon_traitor_poison1": // Tetrodotoxin into spine/neck from behind (weapon_traitor_poison1.lua:93-105)
				if ( secondary ) return;
				var victim = FindLookedOrganism( ply, 68f );
				if ( victim?.Player is not null && victim.Alive )
				{
					bool victimIncap = victim.Otrub || (victim.Player.Fake?.IsFaked ?? false);
					var toAttacker = (ply.WorldPosition - victim.Player.WorldPosition).WithZ( 0f ).Normal;
					var victimFwd = victim.Player.SyncedEyeAngles.ToRotation().Forward.WithZ( 0f ).Normal;
					bool fromBehind = Vector3.Dot( victimFwd, toAttacker ) < -0.5f; // >= 120° approach angle
					if ( !victimIncap && !fromBehind )
					{
						ply.ChatNotice( "Must inject tetrodotoxin into the spine/neck from behind.", ZNotifyTone.Neutral );
						return;
					}
					victim.Poison1Start = Time.Now;
					BroadcastRawSoundRpc( "snd_jack_hmcd_needleprick.wav", e.Position + e.Forward * 24f, 0.55f, 1f );
					ply.ChatNotice( "Silently injected tetrodotoxin...", ZNotifyTone.Traitor );
					ply.Inventory.RemoveItem( item );
					ply.Inventory.SelectHands();
				}
				break;

			case "weapon_traitor_poison2": // VX coat prop or ground pickup (do NOT filter out "pickup"!; #141)
				if ( secondary ) return;
				var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 75f ), ply )
					.WithoutTags( "effect", "trigger" ).Run();
				if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject.GetComponentInParent<ZPlayer>() is null )
				{
					var pp = tr.GameObject.GetComponent<ZPoisonedProp>() ?? tr.GameObject.AddComponent<ZPoisonedProp>();
					pp.IsVxPoisoned = true;
					BroadcastRawSoundRpc( "snd_jack_hmcd_needleprick.wav", tr.HitPosition, 0.5f, 1.05f );
					ply.ChatNotice( "Coated object with VX nerve agent.", ZNotifyTone.Traitor );
					ply.Inventory.RemoveItem( item );
					ply.Inventory.SelectHands();
				}
				break;

			case "weapon_traitor_poison3": // Cyanide canister placed at trace hit (#141)
				if ( secondary ) return;
				var cTr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 64f ), ply )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				var cPos = cTr.Hit ? (cTr.HitPosition + cTr.Normal * 3f) : (e.Position + e.Forward * 36f);
				ZCyanideCloud.Spawn( Scene, cPos, ply.GameObject );
				BroadcastRawSoundRpc( "physics/metal/soda_can_impact_hard2.wav", cPos, 0.7f, 1f );
				ply.ChatNotice( "Armed HCN cyanide canister (10s delay)!", ZNotifyTone.Traitor );
				ply.Inventory.RemoveItem( item );
				ply.Inventory.SelectHands();
				break;

			case "weapon_traitor_poison4": // Curare coat ground weapon pickup within 64 HU OR held sharp blade/medical/tool (#120, #141)
				if ( secondary ) return;
				var p4Tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 64f ), ply )
					.WithoutTags( "effect", "trigger" ).Run();
				var groundWep = p4Tr.Hit ? p4Tr.GameObject?.GetComponentInParent<ZWorldPickup>() : null;
				if ( !groundWep.IsValid() )
				{
					var p4Sph = IgnoreSelf( Scene.Trace.Sphere( 4.5f, e.Position, e.Position + e.Forward * 64f ), ply )
						.WithoutTags( "effect", "trigger" ).Run();
					if ( p4Sph.Hit )
					{
						var cand = p4Sph.GameObject?.GetComponentInParent<ZWorldPickup>();
						if ( cand.IsValid() ) { p4Tr = p4Sph; groundWep = cand; }
					}
				}
				if ( groundWep.IsValid() && groundWep.Kind == "weapon" )
				{
					try
					{
						ZWeaponItem gItem = null;
						if ( !string.IsNullOrEmpty( groundWep.ItemJson ) )
							gItem = Json.Deserialize<ZWeaponItem>( groundWep.ItemJson );
						gItem ??= ZWeaponItem.Create( groundWep.ItemId );
						var gDef = gItem is not null ? ZWeaponDatabase.Get( gItem.WeaponId ) : null;
						if ( gItem is not null && gDef is not null && ((gDef.Category == ZWeaponCategory.Melee && !gDef.IsBlunt) || CurareExtraIds.Contains( gDef.Id )) )
						{
							gItem.CurarePoisoned = true;
							groundWep.ItemJson = Json.Serialize( gItem );
							BroadcastRawSoundRpc( "snd_jack_hmcd_needleprick.wav", p4Tr.HitPosition, 0.55f, 1f );
							ply.ChatNotice( $"Coated dropped {gDef.Name} with curare.", ZNotifyTone.Traitor );
							ply.Inventory.RemoveItem( item );
							ply.Inventory.SelectHands();
							return;
						}
					}
					catch { }
				}
				var curTarget = ply.Inventory.Items.FirstOrDefault( i => i != item && !i.CurarePoisoned
					&& ZWeaponDatabase.Get( i.WeaponId ) is { } td
					&& ((td.Category == ZWeaponCategory.Melee && !td.IsBlunt) || CurareExtraIds.Contains( td.Id )) );
				if ( curTarget is not null )
				{
					curTarget.CurarePoisoned = true;
					BroadcastRawSoundRpc( "snd_jack_hmcd_needleprick.wav", e.Position, 0.55f, 1f );
					ply.ChatNotice( $"Coated {ZWeaponDatabase.Get( curTarget.WeaponId )?.Name} with curare.", ZNotifyTone.Traitor );
					ply.Inventory.RemoveItem( item );
					ply.Inventory.SelectHands();
				}
				else ply.ChatNotice( "Aim at a dropped blade/medical item or carry one to coat with curare.", ZNotifyTone.Neutral );
				break;

			case "weapon_traitor_poison_consumable": // LMB spikes dropped food/meds; RMB spikes carried food/meds (never silently falls back on LMB miss)
				if ( item.MedPool <= 0f )
				{
					ply.ChatNotice( "Cyanide capsule is empty.", ZNotifyTone.Neutral );
					return;
				}
				if ( !secondary )
				{
					var kcnTr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 78f ), ply )
						.WithoutTags( "effect", "trigger" ).Run();
					var groundMed = kcnTr.Hit ? kcnTr.GameObject?.GetComponentInParent<ZWorldPickup>() : null;
					if ( !groundMed.IsValid() )
					{
						var kcnSph = IgnoreSelf( Scene.Trace.Sphere( 4.5f, e.Position, e.Position + e.Forward * 78f ), ply )
							.WithoutTags( "effect", "trigger" ).Run();
						if ( kcnSph.Hit )
						{
							var cand = kcnSph.GameObject?.GetComponentInParent<ZWorldPickup>();
							if ( cand.IsValid() ) { kcnTr = kcnSph; groundMed = cand; }
						}
					}
					if ( groundMed.IsValid() && groundMed.Kind == "weapon" )
					{
						try
						{
							ZWeaponItem gmItem = null;
							if ( !string.IsNullOrEmpty( groundMed.ItemJson ) )
								gmItem = Json.Deserialize<ZWeaponItem>( groundMed.ItemJson );
							gmItem ??= ZWeaponItem.Create( groundMed.ItemId );
							var gmDef = gmItem is not null ? ZWeaponDatabase.Get( gmItem.WeaponId ) : null;
							if ( gmItem is not null && gmDef is not null && (gmDef.Category is ZWeaponCategory.Consumable or ZWeaponCategory.Medicine || KcnSpikableIds.Contains( gmDef.Id )) )
							{
								gmItem.KcnPotency += 1f;
								groundMed.ItemJson = Json.Serialize( gmItem );
								item.MedPool = MathF.Max( 0f, item.MedPool - 1f );
								int mgLeft = (int)MathF.Round( item.MedPool * 140f );
								BroadcastRawSoundRpc( "snd_jack_hmcd_needleprick.wav", kcnTr.HitPosition, 0.5f, 1.05f );
								ply.ChatNotice( $"Spiked dropped {gmDef.Name} with KCN ({mgLeft} mg left).", ZNotifyTone.Traitor );
								ply.Inventory.PushSync();
								ply.Inventory.SelectHands();
								return;
							}
						}
						catch { }
					}
					ply.ChatNotice( "Aim at dropped food/medicine [LMB], or press [RMB] to spike carried food/medicine.", ZNotifyTone.Neutral );
					return;
				}
				var med = ply.Inventory.Items
					.Where( i => i != item && ZWeaponDatabase.Get( i.WeaponId ) is { } md
						&& (md.Category is ZWeaponCategory.Consumable or ZWeaponCategory.Medicine || KcnSpikableIds.Contains( md.Id )) )
					.OrderBy( i => i.KcnPotency )
					.FirstOrDefault();
				if ( med is not null )
				{
					med.KcnPotency += 1f;
					item.MedPool = MathF.Max( 0f, item.MedPool - 1f );
					int mgLeft = (int)MathF.Round( item.MedPool * 140f );
					BroadcastRawSoundRpc( "snd_jack_hmcd_needleprick.wav", e.Position, 0.5f, 1.05f );
					ply.ChatNotice( $"Spiked {ZWeaponDatabase.Get( med.WeaponId )?.Name} with KCN ({mgLeft} mg left).", ZNotifyTone.Traitor );
					ply.Inventory.PushSync();
					ply.Inventory.SelectHands();
				}
				else ply.ChatNotice( "Carry food/medicine to spike with [RMB], or aim at a dropped item with [LMB].", ZNotifyTone.Neutral );
				break;

			case "weapon_traitor_suit": // LMB equip disguise, RMB unequip disguise + broadcast equip1..5.wav (#141)
				bool wantDisguise = !secondary;
				if ( ply.DisguisedAsTraitor == wantDisguise )
				{
					ply.ChatNotice( wantDisguise ? "Disguise already equipped (press [RMB] to remove)." : "Not currently wearing disguise.", ZNotifyTone.Neutral );
					return;
				}
				ply.DisguisedAsTraitor = wantDisguise;
				ply.ClothingRevision++;
				ply.RebuildClothing();
				BroadcastRawSoundRpc( $"snds_jack_gmod/equip{Game.Random.Int( 1, 5 )}.wav", e.Position, 0.7f, 1f );
				ply.ChatNotice( wantDisguise ? "Disguise equipped." : "Disguise removed.", ZNotifyTone.Traitor );
				ply.Inventory.SelectHands();
				break;
		}
	}

	private void FireTaser( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool hasValidatedMuzzle = false, Vector3 validatedPos = default, Vector3 validatedDir = default )
	{
		if ( !Networking.IsHost || !ply.IsValid() || def is null || item is null ) return;
		var e = ply.GetEyeTransform();

		int taserCharges = item.Clip > 0 ? item.Clip : (int)MathF.Ceiling( item.MedPool );
		if ( taserCharges <= 0 )
		{
			NextFireTime = Time.Now + 0.35f;
			PlayDryFireSound( ply, def );
			ply.ChatNotice( "No taser cartridges left. Press [R] to reload.", ZNotifyTone.Neutral );
			return;
		}

		if ( item.Clip > 0 ) item.Clip--;
		else item.MedPool = MathF.Max( 0f, item.MedPool - 1f );
		NextFireTime = Time.Now + 1.2f;
		_lastShotTime = Time.Now;
		BroadcastWeaponAnimRpc( "fire", 0.35f, false, false, 0.02f );
		BroadcastRawSoundRpc( "realtasesound.wav", e.Position, 0.85f, Game.Random.Float( 0.9f, 1.0f ) );

		// Self-tase when in suicide mode (#439 #6; exact weapon_taser.lua:203-205 stun formula)
		if ( IsSuiciding && def.CanSuicide )
		{
			IsSuiciding = false;
			var sOrg = ply.Organism;
			bool sDrug = sOrg.Analgesia > 0.5f;
			float sMul = sDrug ? 0.2f : 1f;
			float sDur = Game.Random.Float( 5f, 7f ) * sMul;
			sOrg.TaseredUntil = Time.Now + sDur;
			sOrg.TaserRemaining = sDur;
			sOrg.AvgPain += 9f;
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastPrefabFxRpc( ZModels.FxSparks, e.Position + e.Forward * 6f, ZBallistics.SafeLookAt( -e.Forward ), 0.8f, 0.9f, Guid.Empty );
			BroadcastRawSoundRpc( "tazer.wav", e.Position, 0.85f, 1f );
			sOrg.ApplyDamage( new ZDamageRequest { Amount = 5f, Type = ZDamageType.Slash, Position = e.Position, Origin = e.Position, Direction = -e.Forward, HitGroup = ZHitGroup.Chest, Attacker = ply.GameObject, WeaponId = def.Id, Penetration = 2f } );
			sOrg.StunPlayer( sDur + 3f * sMul );
			if ( ply.Fake.IsValid() ) ply.Fake.IsTasedActive = true;
			ply.Inventory.PushSync();
			return;
		}

		// Headless-safe muzzle pose (works identically on listen host and dedicated servers without mounted GMod .vmdl)
		Vector3 taserPos;
		Vector3 taserDir;
		if ( hasValidatedMuzzle && IsFiniteVec3( validatedPos ) && IsFiniteVec3( validatedDir ) && validatedDir.LengthSquared > 0.01f )
		{
			taserPos = validatedPos;
			taserDir = validatedDir.Normal;
		}
		else
		{
			Angles shotEye = ply.IsLocalHuman ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
			float shotLean = ply.IsLocalHuman ? ply.LocalLean : ply.LeanAmount;
			RefreshFirearmPoseForShot( ply, def, item, shotEye, ply.EffectiveAiming, shotLean, ply.IsCrouching, out taserPos, out taserDir );
			if ( !IsFiniteVec3( taserPos ) || !IsFiniteVec3( taserDir ) || taserDir.LengthSquared < 0.01f )
			{
				taserPos = e.Position + e.Forward * 12f;
				taserDir = e.Forward;
			}
		}

		// Anti-wall-clip back-trace from eye so point-blank targets inside barrel length are always hit
		var (_, backPt, _) = ZMath.DistanceToLine( taserPos, taserPos - taserDir * 40f, e.Position );
		var clipTr = IgnoreSelf( Scene.Trace.Ray( backPt, taserPos ), ply )
			.WithoutTags( "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
		var taserSrc = clipTr.Hit
			? (clipTr.Distance > 2f ? (clipTr.HitPosition - clipTr.Direction * 2f) : backPt)
			: taserPos;

		const float taserRange = 220f;
		var rayTr = IgnoreSelf( Scene.Trace.Ray( taserSrc, taserSrc + taserDir * taserRange ), ply )
			.WithoutTags( "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();

		static ZPlayer ExtractPlayer( GameObject go ) =>
			go?.GetComponentInParent<ZPlayer>() ?? go?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;

		var hitTr = rayTr;
		var hitPly = rayTr.Hit ? ExtractPlayer( rayTr.GameObject ) : null;
		if ( hitPly == ply ) hitPly = null;

		// Dual-prong slight spread tolerance (3.0 HU sphere probe clipped to world wall distance) for moving targets & ragdolls
		if ( hitPly is null )
		{
			float wallClip = rayTr.Hit ? MathF.Max( rayTr.Distance, 2f ) : taserRange;
			var probeTr = IgnoreSelf( Scene.Trace.Ray( taserSrc, taserSrc + taserDir * wallClip ).Radius( 3.0f ), ply )
				.WithoutTags( "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
			if ( probeTr.Hit )
			{
				var probePly = ExtractPlayer( probeTr.GameObject );
				if ( probePly is not null && probePly != ply )
				{
					hitTr = probeTr;
					hitPly = probePly;
				}
			}
		}

		if ( hitTr.Hit )
		{
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastPrefabFxRpc( ZModels.FxSparks, hitTr.HitPosition, ZBallistics.SafeLookAt( -taserDir ), 0.8f, 0.9f, Guid.Empty );
			var tOrg = hitPly is not null && hitPly != ply ? hitPly.Organism : null;
			if ( tOrg is not null && tOrg.Alive )
			{
				bool drugged = tOrg.Analgesia > 0.5f;
				float drugMul = drugged ? 0.2f : 1f;
				float dur = Game.Random.Float( 5f, 7f ) * drugMul;
				tOrg.TaseredUntil = Time.Now + dur;
				tOrg.TaserRemaining = dur;
				tOrg.AvgPain += 9f;
				BroadcastRawSoundRpc( "tazer.wav", hitTr.HitPosition, 0.85f, 1f );
				// 5% improvised defibrillation / arrhythmia toggle (#120)
				if ( Game.Random.Float() < 0.05f )
				{
					tOrg.HeartStop = !tOrg.HeartStop;
					if ( !tOrg.HeartStop ) tOrg.Pulse = MathF.Max( tOrg.Pulse, 45f );
				}
				tOrg.ApplyDamage( new ZDamageRequest
				{
					Amount = 5f,
					Type = ZDamageType.Slash,
					Position = hitTr.HitPosition,
					Origin = taserSrc,
					Direction = taserDir,
					Force = taserDir * 300f,
					HitGroup = ZHitGroup.Chest,
					Attacker = ply.GameObject,
					WeaponId = def.Id,
					Penetration = 2f
				} );
				tOrg.StunPlayer( dur + 3f * drugMul );
				if ( hitPly.Fake.IsValid() ) hitPly.Fake.IsTasedActive = true;
				ply.ChatNotice( "Target incapacitated by taser!", ZNotifyTone.Good );
			}
		}
		ply.Inventory.PushSync();
	}

	// ---- TOOLS ----
	private void UseToolItem( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool secondary )
	{
		var e = ply.GetEyeTransform();
		switch ( def.Id )
		{
			case "weapon_taser":
				if ( !secondary ) FireTaser( ply, def, item );
				break;

			case "weapon_tranquilizer":
				if ( !secondary && def.IsFirearm ) FireGun( ply, def, item );
				break;

			case "weapon_handcuffs":
				if ( secondary ) return;
				NextFireTime = Time.Now + 0.8f;
				var cOrg = FindLookedOrganism( ply, 110f );
				if ( cOrg is not null && cOrg.Alive && !cOrg.Handcuffed && cOrg.Player.IsValid() )
				{
					// Exact weapon_handcuffs.lua: disallow SWAT cuffing SWAT, require faked/incap or near-stationary target (#189)
					if ( ply.Role == ZRole.SWAT && cOrg.Player.Role == ZRole.SWAT )
					{
						ply.ChatNotice( "Cannot handcuff a fellow SWAT officer.", ZNotifyTone.Neutral );
						return;
					}
					bool targetFaked = cOrg.Player.Fake?.IsFaked == true;
					if ( !targetFaked && !cOrg.Otrub && cOrg.Player.GetVelocity().Length > 15f )
					{
						ply.ChatNotice( "Target must be still or incapacitated to handcuff.", ZNotifyTone.Neutral );
						return;
					}
					cOrg.Handcuffed = true;
					if ( cOrg.Player.Weapons.IsValid() )
					{
						cOrg.Player.Weapons.CuffedByConsumable = ply.Role != ZRole.SWAT;
						cOrg.Player.Weapons.OnHandcuffed();
					}
					cOrg.Player.Inventory?.SelectHands();
					BroadcastWeaponAnimRpc( "attack", 1.5f, false, false, 0.05f );
					BroadcastRawSoundRpc( "weapons/357/357_reload3.wav", e.Position, 0.85f, 1f );
					ply.ChatNotice( $"Handcuffed {cOrg.Player.RpName}.", ZNotifyTone.Good );
					cOrg.Player.Notify( "You have been handcuffed!", ZNotifyTone.Danger, 4f );
					if ( ply.Role != ZRole.SWAT )
						ply.Inventory.RemoveItem( item );
					ply.Inventory.SelectHands();
				}
				break;

			case "weapon_handcuffs_key":
				if ( !secondary )
					ply.ChatNotice( "Hold [LMB] to unlock handcuffs...", ZNotifyTone.Neutral );
				break;

			case "weapon_hg_jam":
				if ( !secondary )
					ply.ChatNotice( "Hold [LMB] near a door to wedge it shut...", ZNotifyTone.Neutral );
				break;

			case "weapon_ducttape":
				if ( !secondary )
				{
					if ( ply.Organism.LArmAmputated || ply.Organism.RArmAmputated )
						ply.ChatNotice( "Need both hands to apply duct tape.", ZNotifyTone.Warn );
					else
						ply.ChatNotice( "Hold [LMB] close to a door or downed body to tape...", ZNotifyTone.Neutral );
				}
				break;

			case "weapon_matches":
				if ( !secondary )
				{
					if ( !IsMatchLit )
					{
						if ( item.MedPool <= 0f )
						{
							ply.ChatNotice( "Match box is empty.", ZNotifyTone.Warn );
							ply.Inventory.RemoveItem( item );
							ply.Inventory.SelectHands();
							return;
						}
						item.MedPool = MathF.Max( 0f, item.MedPool - 1f );
						IsMatchLit = true;
						_matchLitUntil = Time.Now + 12.0f;
						_nextMatchPassiveTick = Time.Now + 0.2f;
						NextFireTime = Time.Now + 0.45f;
						ply.Inventory.PushSync();
						BroadcastMatchStrikeRpc();
						ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( e.Position + e.Forward * 14f, "mount://gmod/sound/f_firematch_strike.wav.vsnd", ZSounds.FireLoop, 0.72f, Game.Random.Float( 0.94f, 1.06f ), 900f );
					}
					else
					{
						var des = e.Position + e.Forward * 18f + e.Right * 2f;
						var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, des ), ply )
							.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
						var spawnPos = tr.Hit ? (tr.HitPosition - e.Forward * 3f) : des;
						float remBurn = Math.Clamp( _matchLitUntil - Time.Now, 2.5f, 6.5f );
						ZMatchEntity.Spawn( Scene, spawnPos, e.Forward * 300f + Vector3.Up * 65f + ply.GetVelocity() * 0.5f, ply.GameObject, burnDuration: remBurn, playStrikeSound: false );
						IsMatchLit = false;
						_matchLitUntil = 0f;
						NextFireTime = Time.Now + 0.45f;
						ply.BroadcastGestureAnimRpc( "range_grenade" );
						BroadcastRawSoundRpc( "weapons/slam/throw.wav", e.Position, 0.42f, Game.Random.Float( 1.25f, 1.40f ) );
						if ( item.MedPool <= 0f )
						{
							ply.Inventory.RemoveItem( item );
							ply.Inventory.SelectHands();
						}
					}
				}
				else
				{
					if ( !IsMatchLit )
					{
						ply.ChatNotice( "Press [LMB] to strike a match first.", ZNotifyTone.Neutral );
						return;
					}
					bool ignited = TryDirectIgniteWithMatch( ply, e );
					IsMatchLit = false;
					_matchLitUntil = 0f;
					NextFireTime = Time.Now + 0.40f;
					if ( !ignited )
						BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", e.Position, 0.35f, 1.25f );
					if ( item.MedPool <= 0f )
					{
						ply.Inventory.RemoveItem( item );
						ply.Inventory.SelectHands();
					}
				}
				break;

			case "weapon_hg_extinguisher":
				if ( item.ModeFlag == 0 )
				{
					if ( secondary )
					{
						if ( ply.Organism.Stamina > 90f && !_meleeInAttack && Time.Now - BlockStartTime >= 1f && Time.Now >= _lastBlockedHitTime + 3f )
						{
							IsBlocking = true;
							BlockStartTime = Time.Now;
							BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", e.Position, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );
							ApplyGunPunchToOwner( ply, new Angles( -2f, 0f, 3f ) );
						}
					}
					else
					{
						PerformMelee( ply, def, item, primary: true );
					}
				}
				break;

			case "weapon_hg_shuriken":
				if ( secondary ) return;
				NextFireTime = Time.Now + 0.6f;
				ply.BroadcastGestureAnimRpc( "range_grenade" );
				BroadcastRawSoundRpc( "weapons/slam/throw.wav", e.Position, 0.72f, 1.25f );
				var shuDes = e.Position + e.Forward * 18f + e.Right * 3f;
				var shuTr = IgnoreSelf( Scene.Trace.Ray( e.Position, shuDes ), ply )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				var shuPos = shuTr.Hit ? (shuTr.HitPosition - e.Forward * 4f) : shuDes;
				ZThrowableWeapon.Spawn( Scene, def.Id, shuPos, e.Forward * 1100f + ply.GetVelocity() * 0.4f, e.Rotation, ply.GameObject, item.CurarePoisoned, 15f );
				ply.Inventory.RemoveItem( item );
				ply.Inventory.SelectHands();
				break;

			case "weapon_hg_motiontracker":
				if ( secondary ) return;
				NextFireTime = Time.Now + 0.8f;
				var mTr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 90f ), ply )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				if ( !mTr.Hit )
				{
					ply.ChatNotice( "Aim at a nearby surface (<= 90 HU) to mount the motion detector.", ZNotifyTone.Neutral );
					return;
				}
				ZMotionDetector.Spawn( Scene, mTr.HitPosition + mTr.Normal * 2f, ZBallistics.SafeLookAt( mTr.Normal ), ply.GameObject );
				ply.ChatNotice( "Motion detector mounted (arms in 1.5s)!", ZNotifyTone.Good );
				ply.Inventory.RemoveItem( item );
				ply.Inventory.SelectHands();
				break;

			case "weapon_walkie_talkie":
				NextFireTime = Time.Now + 0.25f;
				if ( ply.PlayerData.IsValid() )
				{
					if ( ply.NetInputUse )
					{
						int nextCh = ply.PlayerData.RadioChannelTenths + (secondary ? -1 : 1);
						if ( nextCh < 880 ) nextCh = 1080;
						if ( nextCh > 1080 ) nextCh = 880;
						ply.PlayerData.RadioChannelTenths = nextCh;
					}
					else
					{
						int[] presets = [ 886, 923, 975, 1018, 1078 ];
						int idx = Array.IndexOf( presets, ply.PlayerData.RadioChannelTenths );
						int nextIdx = idx < 0 ? 0 : (idx + (secondary ? presets.Length - 1 : 1)) % presets.Length;
						ply.PlayerData.RadioChannelTenths = presets[nextIdx];
					}
					BroadcastRawSoundRpc( "radiotune.mp3", e.Position, 0.55f, 1f );
					ply.ChatNotice( $"Radio tuned to {ply.PlayerData.RadioMhz:F1} MHz", ZNotifyTone.Info );
				}
				break;

			case "weapon_hg_bugbait":
				NextFireTime = Time.Now + 0.85f;
				BroadcastWeaponAnimRpc( "throw", 0.55f, false, false, 0.03f );
				ply.BroadcastGestureAnimRpc( "gesture_item_throw" );
				float bbSpeed = secondary ? 400f : 600f;
				var bbDes = e.Position + e.Forward * 20f + e.Right * 4f;
				var bbTr = IgnoreSelf( Scene.Trace.Ray( e.Position, bbDes ), ply )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				var bbPos = bbTr.Hit ? (bbTr.HitPosition - e.Forward * 4f) : bbDes;
				ZBugbaitEntity.Spawn( Scene, bbPos, e.Forward * bbSpeed + ply.GetVelocity() * 0.5f );
				BroadcastRawSoundRpc( "weapons/slam/throw.wav", e.Position, 0.65f, 1.15f );
				var players = ZPlayer.GetAllInScene( Scene );
				var lureCenter = e.Position + e.Forward * 260f;
				for ( int pi = 0; pi < players.Count; pi++ )
				{
					var bot = players[pi];
					if ( bot.IsValid() && bot.IsBot && bot != ply && bot.WorldPosition.DistanceSquared( lureCenter ) < 480f * 480f && bot.Bot.IsValid() )
						bot.Organism?.AddNaturalAdrenaline( 0.25f );
				}
				ply.Inventory.SelectHands();
				break;

			case "weapon_grapplinghook":
				HandleGrappleHookInput( ply, secondary );
				break;

			default:
				PerformMelee( ply, def, item, !secondary );
				break;
		}
	}
}

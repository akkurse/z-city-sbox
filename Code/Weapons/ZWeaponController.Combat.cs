namespace ZCity;

public sealed partial class ZWeaponController
{
	// Delayed micro ViewPunch impulses (+0.01s, +0.02s gun kick from sh_spray.lua:115; +0.06s uppercut cam kick)
	private readonly List<(float At, Angles Punch)> _delayedVp2 = new();
	private readonly List<(float At, Angles Punch)> _delayedVp1 = new();

	// 7-ray / sphere-arc melee swing state machine (weapon_melee.lua:794-1417)
	private bool _meleeInAttack;
	private bool _meleeHitConsumed;
	private string _meleeWeaponId = "";
	private bool _meleeIsPrimary;
	private float _meleeWindupEnd;
	private float _meleeActiveEnd;
	private float _meleeActiveLen;
	private float _meleeRawActiveLen;
	private float _meleeNextMultiTick;
	private float _meleePrevSweepFrac = 1f;
	private bool _meleeSwingSfxPlayed;
	private float _lastBlockedHitTime = -10f;
	private float _meleeBlockLockedUntil;
	private readonly HashSet<GameObject> _meleeHitEnts = new();
	private readonly HashSet<GameObject> _meleeFxHitEnts = new();

	// Progressive RMB duct-cut, claw nail-pull, crowbar pry, and furry ragdoll assimilation state
	private ZDoor _doorCutTarget;
	private GameObject _ragdollCutTarget;
	private float _doorCutProgress;
	private float _doorCutNextSfx;
	private ZPlayer _furryAssimTarget;
	private float _furryAssimElapsed;
	private float _nextHl2CookTick;
	private float _grenadePullCdUntil;

	// Deferred melee throw release & empty-hand follow-through state
	private ZWeaponItem _pendingMeleeThrowItem;
	private string _pendingMeleeThrowId = "";
	private float _pendingMeleeThrowReleaseAt;
	private float _pendingMeleeThrowDoneAt;
	private bool _pendingMeleeThrowSpawned;

	// Armed grenade reference so switching weapons / dying / going unconscious still drops the live grenade!
	private ZWeaponItem _armedGrenadeItem;
	private string _armedGrenadeId = "";

	// Exact hands carry state (carryent / carryent2 persisting across weapon switches!)
	private Vector3 _grabLocalOffset;
	private Rotation _grabRelRot = Rotation.Identity;
	private bool _punchLeftNext;

	// Shotgun shell-by-shell phase (0=none, 1=start, 2=insert, 3=finish, 4=cycle, 5=legacy_single)
	private int _shotgunPhase;
	private bool _shotgunNeedsCycle;
	private float _shotgunNextAt;

	private static bool IsNoRecoilWeapon( string id ) => id == "weapon_slugcat";

	private static float GetSprayRandMul( string id ) => id == "weapon_vector" ? 0.25f : 1f;

	private static bool IsMeleeAttackBlunt( ZWeaponDef def, bool isPrimary, int modeFlag )
	{
		if ( def is null ) return true;
		return def.Id switch
		{
			"weapon_ram" or "weapon_hg_extinguisher" or "weapon_hg_bottle"
				or "weapon_brick" or "weapon_hg_mug" or "weapon_hg_stunstick" or "weapon_chair_leg"
				or "weapon_table_leg" or "weapon_bat" or "weapon_pan" or "weapon_leadpipe"
				or "weapon_gymnasticstick" or "weapon_hg_sledgehammer" or "weapon_hg_tonfa" or "weapon_hg_shovel" => true,
			"weapon_hg_crowbar" or "weapon_hg_crowbar_gordon" => isPrimary,
			"weapon_hatchet" or "weapon_tomahawk" or "weapon_hg_machete" => !isPrimary,
			"weapon_hammer" => modeFlag == 0,
			_ => def.IsBlunt
		};
	}

	private static bool CanMeleeSecondary( string id ) => id is not (
		"weapon_hg_axe" or "weapon_hg_stunstick" or "weapon_chair_leg"
		or "weapon_table_leg" or "weapon_hg_bottlebroken" or "weapon_ram" );

	private static bool CanMeleeToggleMode( string id ) => id is
		"weapon_hammer" or "weapon_melee" or "weapon_buck200knife" or "weapon_sogknife" or "weapon_pocketknife";

	private static bool IsMeleeThrowable( string id ) => id is
		"weapon_tomahawk" or "weapon_hatchet" or "weapon_hg_spear" or "weapon_hg_spear_knife"
		or "weapon_hg_spear_pro" or "weapon_brick" or "weapon_hg_bottle" or "weapon_hg_mug"
		or "weapon_hg_glassshard" or "weapon_hg_glassshard_taped";

	// Exact 100% zcity-src SWEP.AnimAlwaysBack = true list (hatchet, hg_axe, hg_shovel, hg_tonfa, tomahawk)
	private static bool IsMeleeAnimAlwaysBack( string id ) => id is
		"weapon_hatchet" or "weapon_hg_axe" or "weapon_hg_shovel" or "weapon_hg_tonfa" or "weapon_tomahawk";

	private static bool IsNoSpoonGrenade( string id ) => id is
		"weapon_hg_molotov_tpik" or "weapon_hg_pipebomb_tpik" or "weapon_hg_smokenade_tpik";

	private static bool IsUzrgGrenade( string id ) => id is
		"weapon_hg_f1_tpik" or "weapon_hg_rgd_tpik" or "weapon_hg_type59_tpik" or "weapon_hg_flashbang_tpik";

	private void ApplyCameraPunchToOwner( ZPlayer ply, Angles punch )
	{
		if ( !ply.IsValid() || ply.IsBot ) return;
		if ( ply.IsLocalHuman ) ply.AddCameraPunch( punch );
		else ApplyCameraPunchOwnerRpc( punch );
	}

	[Rpc.Owner]
	private void ApplyCameraPunchOwnerRpc( Angles punch )
	{
		if ( Player.IsValid() ) Player.AddCameraPunch( punch );
	}

	private void ApplyGunPunchToOwner( ZPlayer ply, Angles punch )
	{
		if ( !ply.IsValid() || ply.IsBot ) return;
		if ( ply.IsLocalHuman ) ply.AddGunPunch( punch );
		else ApplyGunPunchOwnerRpc( punch );
	}

	[Rpc.Owner]
	private void ApplyGunPunchOwnerRpc( Angles punch )
	{
		if ( Player.IsValid() ) Player.AddGunPunch( punch );
	}

	// =========================================================================
	// Exact sh_spray.lua recoil/spray integration
	// =========================================================================
	private float GetPrimaryMul( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, float wepForce )
	{
		float mul = (0.5f + MathF.Max( wepForce / 110f - 1f, 0f ))
			* (ply.IsCrouching ? 0.75f : 1f)
			* (!string.IsNullOrEmpty( item?.BarrelId ) ? 0.75f : 1f)
			* (item is { Suppressed: true } ? 0.75f : 1f)
			* (ply.Organism?.ComputeRecoilMultiplier() ?? 1f)
			* Math.Clamp( ZConVars.RecoilMul, 0.05f, 5f );
		return mul;
	}

	private void ApplyPrimarySpreadLocal( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, float rawDmg, float wepForce, float ammoForce, int numBullet, int sprayI )
	{
		var org = ply.Organism;
		var ex = _curExact;
		_lastShootRealTime = Time.Now;
		_lastForce = ammoForce;
		_lastNumBullet = Math.Max( 1, numBullet );
		_shootAnimVal = ex?.ShootAnimMul > 0.05f ? ex.ShootAnimMul : 2f;
		_shotPulse = MathF.Min( 3f, _shotPulse + numBullet );
		_shot2Pulse = MathF.Min( 1f, _shot2Pulse + 1f );

		if ( IsNoRecoilWeapon( def?.Id ) ) return;

		float addSprayMul = ex?.AddSprayMul > 0.01f ? ex.AddSprayMul : 1f;
		float recoilMul = ex?.RecoilMul > 0.01f ? ex.RecoilMul : 0.8f;
		float camShakeMul = ex?.CameraShakeMul > 0.01f ? ex.CameraShakeMul : 1f;
		float podkid = ex?.Podkid ?? 1f;
		float randMul = GetSprayRandMul( def?.Id );
		float spreadMul = Math.Clamp( ZConVars.SpreadMul, 0.05f, 5f );
		bool pistol = IsPistolHold( def, ex );
		bool zoom = ply.EffectiveAiming || DebugForceAds;
		int posture = ply.WeaponPosture;

		float mul = GetPrimaryMul( ply, def, item, wepForce );
		float fScale = (rawDmg / 100f) * addSprayMul * numBullet * MathF.Min( sprayI / 30f, 0.6f );
		if ( org is not null )
			mul *= (org.LArm + org.RArm + 2f) + (org.LArmAmputated ? 5f : 0f) + (org.RArmAmputated ? 5f : 0f);
		if ( (posture is 7 or 8 && pistol) || HasPinnedCarry ) mul *= 2f;
		mul *= recoilMul * (ply.IsCrouching ? 0.75f : 1f) * (ply.IsRestingBipod ? 0.1f : 1f);

		var angRand = new Angles( -Game.Random.Float( 0.03f, 0.05f ), (Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f) * Game.Random.Float( 0.03f, 0.05f ), 0f );
		Angles spray;
		if ( sprayI < 3 )
			spray = angRand;
		else if ( ex?.Spray is { Length: > 0 } arr )
			spray = sprayI - 1 < arr.Length ? arr[sprayI - 1] : new Angles( 0.01f, 0f, 0f );
		else
			spray = new Angles( -0.02f - MathF.Cos( sprayI ) * 0.01f, MathF.Cos( sprayI * sprayI ) * 0.01f, 0f );

		if ( ex is not null && (ex.SprayRandMin != Angles.Zero || ex.SprayRandMax != Angles.Zero) )
		{
			var sr = new Angles(
				Game.Random.Float( ex.SprayRandMin.pitch, ex.SprayRandMax.pitch ),
				Game.Random.Float( ex.SprayRandMin.yaw, ex.SprayRandMax.yaw ),
				0f );
			spray += sr * (addSprayMul * mul * randMul);
		}

		var angRand2 = ZMath.AngleRand( -fScale, fScale );
		var angRand3 = new Angles( angRand2.pitch, angRand2.yaw, 0f );
		if ( !(ex?.SprayRandOnly ?? false) )
		{
			// Exact sh_spray.lua:99: grip recoilReduction applies inside !SprayRandOnly after SprayRand
			string gripId = item?.GripId ?? "";
			if ( !string.IsNullOrEmpty( gripId ) && ZAttachmentExactData.TryGet( gripId, out var gEx ) && gEx.RecoilReduction > 0.05f )
				mul *= gEx.RecoilReduction;

			angRand2.pitch = ZMath.Clamp( -MathF.Abs( angRand2.pitch ), -10f, -fScale / 1.5f );
			angRand2.yaw = Math.Clamp( angRand2.yaw, -1f, 1f );
			var a2 = new Angles( angRand2.pitch, angRand2.yaw, 0f );
			// Exact sh_spray.lua:98,101-108: mulhuy = FullRealismMode ? 10 : 1 on ViewPunch2; angRand * 2 * randMul
			float mulhuy = ZConVars.FullRealismMode ? 10f : 1f;
			spray += angRand * (2f * randMul);
			ply.AddGunPunch( a2 * (mul * 0.5f * (posture == 1 && !zoom ? 3f : 1f) * 0.25f * mulhuy) );
			ply.AddCameraPunch( a2 * (mul * (ZConVars.CoolCamera ? 3f : 1f)) );
		}
		spray *= spreadMul;

		// Exact sh_spray.lua:116: self.NumBullet and self.NumBullet * 3 or 1; Force2 = ammoForce
		float nbMul = numBullet > 1 ? numBullet * 3f : 1f;
		float mul2 = mul * (ammoForce / 100f) * (pistol ? 2f : 1f) * nbMul;
		var kick2 = new Angles( -Game.Random.Float( 1f, 2f ), -Game.Random.Float( -1f, 1f ), 0f ) * mul2;
		var kick1 = new Angles( -Game.Random.Float( 1f, 2f ), -Game.Random.Float( -1f, 1f ), 0f ) * mul2;
		ply.AddGunPunch( kick2 );
		ply.AddCameraPunch( kick1 * -0.5f );
		_delayedVp2.Add( (Time.Now + 0.01f, new Angles( -Game.Random.Float( 1f, 2f ), Game.Random.Float( -1f, 1f ), 0f ) * mul2) );
		_delayedVp2.Add( (Time.Now + 0.02f, new Angles( Game.Random.Float( 1f, 2.4f ), 0f, 0f ) * mul2) );

		// Exact sh_spray.lua:123-127: rotate (pitch, yaw) cleanly by eyeRoll around Forward (continuous across +-180 deg, no double-flip!)
		var sprayAng = (spray * ((ply.IsRestingBipod ? 0.1f : 1f) * 8f) + angRand3 * addSprayMul).WithRoll( 0f );
		sprayAng = ZPlayer.RotateAnglesDeltaByRoll( sprayAng, ply.LocalEyeAngles.roll );
		ply.AddEyeAnglesDelta( sprayAng * (3f * (org?.ComputeRecoilMultiplier() ?? 1f) * (posture == 1 && !zoom ? 0.1f : 1f) * 0.25f) );

		float r1 = Game.Random.Float( 1f, 2f );
		float r2 = Game.Random.Float( -1f, 1f );
		ply.AddGunPunch( new Angles( 2f * r1, 2f * r2, 0f ) * (mul2 * 0.5f) );
		ply.AddCameraPunch( new Angles( -2f * r1, -2f * r2, 0f ) * mul2 );

		int maxClip = Math.Max( ZInventory.GetEffectiveClipSize( item, def ), 1 );
		var sprayVel = spray * (mul2 * MathF.Max( (float)sprayI / maxClip, 0.5f ) * addSprayMul * camShakeMul * 12f);
		_sprayAngles.roll += MathF.Max( rawDmg / 100f, 1f ) * addSprayMul * camShakeMul * ((numBullet - 1f) * 0.5f + 1f) * ((podkid - 1f) / 3f + 1f) / 40f;
		_eyeSprayVel += sprayVel * 0.2f;
		_eyeSpray += _eyeSprayVel * (0.2f * (ZMath.FtLerped * 66f));

		_recoilKickBack = Math.Clamp( _recoilKickBack + 1.8f * mul2, 0f, 5.5f );
		_recoilKickPitch = Math.Clamp( _recoilKickPitch + 4.5f * mul2, 0f, 18f );
	}

	private void StepSpray( ZPlayer ply, float dt )
	{
		for ( int i = _delayedVp2.Count - 1; i >= 0; i-- )
		{
			if ( Time.Now >= _delayedVp2[i].At )
			{
				ply.AddGunPunch( _delayedVp2[i].Punch );
				_delayedVp2.RemoveAt( i );
			}
		}
		for ( int i = _delayedVp1.Count - 1; i >= 0; i-- )
		{
			if ( Time.Now >= _delayedVp1[i].At )
			{
				ply.AddCameraPunch( _delayedVp1[i].Punch );
				_delayedVp1.RemoveAt( i );
			}
		}

		// Exact shared.lua:1438-1439 & sh_spray.lua:198: Step_Spray BEFORE Step_SprayVel, rotated into rolled screen plane while faked!
		if ( MathF.Abs( _eyeSpray.pitch ) + MathF.Abs( _eyeSpray.yaw ) + MathF.Abs( _eyeSpray.roll ) > 0.0001f )
		{
			var rotatedSpray = ZPlayer.RotateAnglesDeltaByRoll( _eyeSpray, ply.LocalEyeAngles.roll );
			ply.AddEyeAnglesDelta( rotatedSpray );
		}
		_eyeSpray = ZMath.SlerpAngles( _eyeSpray, Angles.Zero, ZMath.LerpFrameTime2( 0.1f, dt ) );
		_sprayAngles = Angles.Lerp( _sprayAngles, Angles.Zero, ZMath.LerpFrameTime2( 0.1f, dt ) );

		float kVel = ZMath.LerpFrameTime2( 0.95f, dt );
		_eyeSprayVel -= _eyeSprayVel * kVel;
		_eyeSpray += _eyeSprayVel * (0.2f * (dt * 66f));
	}

	[Rpc.Owner]
	private void OnFiredExactClientRpc( float rawDmg, float wepForce, float ammoForce, int numBullet, int sprayI, int shotSeq )
	{
		if ( shotSeq > 0 )
		{
			if ( _predictedShotRecoilSeqs.Remove( shotSeq ) ) return;
		}
		else if ( TryConsumePredictedSuppression( ref _suppressServerRecoilCount ) ) return;
		var ply = Player;
		if ( !ply.IsValid() ) return;
		ApplyPrimarySpreadLocal( ply, ply.Inventory?.ActiveDef, ply.Inventory?.ActiveItem, rawDmg, wepForce, ammoForce, numBullet, sprayI );
	}

	// =========================================================================
	// Buttstock bash (E + LMB standing, shared.lua:1379-1423)
	// =========================================================================

	[Rpc.Broadcast]
	private void BroadcastMeleeImpactFxRpc( Vector3 pos, bool isFlesh, bool isBlunt, bool isHeavy, bool isHeadshot, bool isBlocked, string primaryRawSound, float volume )
	{
		if ( Application.IsDedicatedServer ) return;
		ZMath.PlayMeleeImpactLayered( pos, isFlesh, isBlunt, isHeavy, isHeadshot, isBlocked, primaryRawSound, volume );
	}
}

public sealed partial class ZGrappleHookEntity : Component, Component.ICollisionListener
{
	[Sync( SyncFlags.FromHost )] public bool IsAnchored { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid OwnerPlayerId { get; set; }

	private bool _visualApplied;
	private float _spawnedAt;
	private LineRenderer _rope;

	protected override void OnStart()
	{
		ApplyVisual();
	}

	private void ApplyVisual()
	{
		if ( _visualApplied ) return;
		_visualApplied = true;
		var mr = GetComponent<ModelRenderer>();
		if ( mr.IsValid() )
		{
			string mp = ZGModContent.ResolvePath( "mount://gmod/models/weapons/c_models/c_grappling_hook/c_grappling_hook.mdl.vmdl" );
			bool asyncDone = false;
			var mdl = ZGModContent.GetModelOrFallback( mp, ZModels.Box, l =>
			{
				asyncDone = true;
				if ( mr.IsValid() )
				{
					mr.Model = l;
					ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
				}
			}, out bool ok );
			if ( !asyncDone && mdl is not null )
			{
				mr.Model = mdl;
				if ( ok ) ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
				else mr.Tint = new Color( 0.3f, 0.3f, 0.32f );
			}
		}

		if ( !Application.IsDedicatedServer )
		{
			_rope = GetComponent<LineRenderer>() ?? GameObject.AddComponent<LineRenderer>();
			_rope.UseVectorPoints = true;
			_rope.Width = 0.65f;
			_rope.Color = new Color( 0.24f, 0.20f, 0.16f, 0.95f );
			_rope.Lighting = false;
			_rope.CastShadows = false;
			_rope.VectorPoints = [WorldPosition, WorldPosition];
		}
	}

	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}

	protected override void OnUpdate()
	{
		Server_OnUpdate();
	}
}

public sealed partial class ZThrownMeleeProp : Component, Component.ICollisionListener
{
	public static readonly HashSet<ZThrownMeleeProp> All = new();

	[Sync( SyncFlags.FromHost )] public string WeaponId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public bool IsLodged { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid LodgedTargetId { get; set; }
	[Sync( SyncFlags.FromHost )] public string LodgedBoneName { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public Vector3 LodgedLocalPos { get; set; }
	[Sync( SyncFlags.FromHost )] public Rotation LodgedLocalRot { get; set; } = Rotation.Identity;
	public string ItemJson { get; set; } = "";
	public float BaseDamage { get; set; } = 25f;
	public float Penetration { get; set; } = 5f;
	public float MaxSpeed { get; set; } = 1500f;
	public bool IsSharp { get; set; }
	public bool Shatters { get; set; }
	public bool CurarePoisoned { get; set; }
	public GameObject Attacker { get; set; }

	public static bool IsSpearWeapon( string id ) =>
		!string.IsNullOrEmpty( id ) && id.StartsWith( "weapon_hg_spear", StringComparison.OrdinalIgnoreCase );

	private bool _resolved;
	private bool _hasBounced;
	private bool _visualApplied;
	private float _spawnedAt;
	private float _embedPullback;
	private GameObject _cachedTargetGo;
	private Guid _cachedTargetGuid;

	protected override void OnEnabled() => All.Add( this );
	protected override void OnDisabled() => All.Remove( this );
	protected override void OnDestroy() => All.Remove( this );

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

	protected override void OnStart()
	{
		ApplyVisual();
	}

	private void ApplyVisual()
	{
		if ( _visualApplied || string.IsNullOrEmpty( WeaponId ) ) return;
		_visualApplied = true;
		var mr = GetComponent<ModelRenderer>();
		if ( !mr.IsValid() ) return;

		var def = ZWeaponDatabase.Get( WeaponId );
		var asset = ZGModContent.GetWeaponAsset( WeaponId );
		ZWeaponExactData.TryGet( WeaponId, out var ex );

		// Prefer authentic WorldModelExchange -> DropModel -> WeaponModel (never throwing disembodied viewmodel arms for bottles/mugs; #440 #7, #453 #8)
		string mp = null;
		if ( ex is not null && !string.IsNullOrEmpty( ex.WorldModelExchange ) )
			mp = ZGModContent.ResolvePath( "mount://gmod/" + ex.WorldModelExchange + ".vmdl" );
		if ( string.IsNullOrEmpty( mp ) )
			mp = ZGModContent.ResolveWeaponDropModelPath( WeaponId );
		if ( string.IsNullOrEmpty( mp ) )
			mp = ZGModContent.ResolveWeaponModelPath( WeaponId );

		float desiredScale = ex?.ModelScale > 0.05f ? ex.ModelScale : (asset?.Scale > 0.05f ? asset.Scale : 1f);
		float mountedScale = Math.Clamp( desiredScale, 0.25f, 1.5f );

		bool asyncDone = false;
		var mdl = ZGModContent.GetModelOrFallback( mp, def?.WorldModel ?? ZModels.Box, l =>
		{
			asyncDone = true;
			if ( mr.IsValid() )
			{
				mr.Model = l;
				mr.GameObject.WorldScale = mountedScale;
				if ( !string.IsNullOrEmpty( mp ) && mp.Contains( "tfa_nmrih/w_me_", StringComparison.OrdinalIgnoreCase ) )
					mr.SetBodyGroup( "maglite", 0 );
				ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
			}
		}, out bool ok );
		if ( !asyncDone && mdl is not null )
		{
			mr.Model = mdl;
			GameObject.WorldScale = ok ? mountedScale : (def?.ModelScale ?? 1f);
			if ( ok )
			{
				if ( !string.IsNullOrEmpty( mp ) && mp.Contains( "tfa_nmrih/w_me_", StringComparison.OrdinalIgnoreCase ) )
					mr.SetBodyGroup( "maglite", 0 );
				ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( IsLodged )
			UpdateLodgedTransform();
		Server_OnUpdate();
	}

	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}
}

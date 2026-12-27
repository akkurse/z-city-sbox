namespace ZCity;

public sealed partial class ZWeaponController
{
	// Exact homigrad_base GetAdditionalValues / PosAngChanges state (shared.lua:1737-2129, sh_worldmodel.lua:60-670)
	private Vector3 _addPos;
	private Angles _addAng;
	private Vector3 _addPos2;
	private Angles _addAng2;
	private Angles _weaponAng;
	private float _lerpCloseAnim;
	private float _pitchDamp;
	private float _lerpedPositioning = 1f;
	private float _lerpedAngle = 1f;
	private float _zoomAnimLerp;
	private bool _playedAdsIn;
	private bool _wasAimingCloth;
	private float _lastShootRealTime = -10f;
	private float _lastForce = 25f;
	private int _lastNumBullet = 1;
	private float _lastAttChangeTime = -10f;
	private bool _hasLastAttChange;
	private string _lastAttOptic = "";
	private string _lastAttBarrel = "";
	private string _lastAttGrip = "";
	private string _lastAttLaser = "";
	private float _drawCycleStart = -10f;
	private float _drawCycleDur;

	// Cached worldmodel transforms (basePos/baseAng have FakePos/FakeAng inverted out!)
	private Vector3 _desiredPos;
	private Angles _desiredAng;
	private Vector3 _baseGunPos;
	private Angles _baseGunAng;
	private Vector3 _handPos;
	private Angles _handAng;
	private Vector3 _aimAnchorPos;
	private Angles _aimAnchorAng;
	private bool _hasDesiredTransform;
	private bool _hasAnalyticalPose;
	private float _lastWeaponTransformAt = -10f;
	private Rotation _fakeUnrecoiledAimRot = Rotation.Identity;
	private bool _hasFakeUnrecoiledAimRot;
	public float TimeSinceLastShot => Time.Now - _lastShootRealTime;

	// TPIK / melee / hands / medicine procedural inertia
	private float _tpikSprintAnim;
	private Vector3 _meleeVelAdd;
	private Vector3 _meleeVelAddVel;
	private Vector3 _meleeAddPosLerp;
	private Angles _meleeAddAngLerp;
	private Vector3 _meleeImpactPos;
	private Angles _meleeImpactAng;
	private float _meleeWalkTime;
	private float _meleeWalkLerp;
	private float _gripHandLerp = 1f; // 0 = on foregrip, 1 = animation hand pose
	private float _closeAnimDis = 40f;
	private float _extinguisherLerpMode;
	private float _medHoldAnim;
	private float _meleeSuicideCutStart = -10f;
	private float _macheteShoveUntil = -10f;
	private bool _wasMeleeSuiciding;
	private float _meleeThrowStart = -10f;
	private float _meleeThrowReleaseDelay = 0.13f;
	private float _meleeThrowDur = 0f;
	private bool _meleeThrowIsSpear;
	private GameObject _heldMatchGo;
	private GameObject _heldMatchFlameGo;
	private PointLight _heldMatchLight;
	private float _matchStrikeUntil = -10f;
	private Angles _inspectAngVel;
	private Angles _inspectWepAng;
	private string _appliedGripBgSig = "";
	private float _legacyShellStart;
	private float _legacyShellDur;
	private float _lastLegacyShellUntil;

	// Baked c_arms_animations / furry_fists / v_me_fists raised-fist TPIK playback (weapon_hands_sh.lua / coolhands)
	private string _fistsAnimSeq = "";
	private float _fistsAnimStart = -10f;
	private float _fistsAnimDur = 1f;
	private float _fistsPauseUntil;
	private float _fistsLastEvalTime;
	private Vector3 _fistsImpactPos;
	private Angles _fistsImpactAng;
	private bool _wasFistsRaised;
	private ZAnimBank _fistsBankCached;
	private int _fistsBankKind = -1; // 0 = normal, 1 = claw, 2 = coolhands
	private float _fistsBlockingAnim;
	private Vector3 _fistsBlockingR;
	private Vector3 _fistsBlockingL;
	private Angles _coolBlockAngR;
	private Angles _coolBlockAngL;
	private Vector3[] _fistsLocalPos = [];
	private Rotation[] _fistsLocalRot = [];
	private Vector3[] _fistsModelPos = [];
	private Rotation[] _fistsModelRot = [];

	// Synced carry drag state for non-host 1P & all 3P observers (cl_tpik.lua:1465-1525)
	[Sync( SyncFlags.FromHost )] public bool SyncedCarryActive { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedCarryTwoHands { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 SyncedCarryWorldPos { get; set; }

	// Weapon-switch reset tracker, brass knuckles 3D prop & additive translucent laser beam/dot/glare (no DebugOverlay, no opaque simple_color)
	private string _lastTransformWeaponId = "";
	private GameObject _knuckleGo;
	private ModelRenderer _knuckleMr;
	private GameObject _laserDotGo;
	private LineRenderer _laserDotLine;
	private GameObject _laserBeamGo;
	private LineRenderer _laserBeamLine;
	private GameObject _laserGlareGo;
	private LineRenderer _laserGlareLine;

	private static float EaseInOutQuad( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		return x < 0.5f ? 2f * x * x : 1f - MathF.Pow( -2f * x + 2f, 2f ) * 0.5f;
	}

	private static float EaseInOutExpo( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		if ( x <= 0f ) return 0f;
		if ( x >= 1f ) return 1f;
		return x < 0.5f ? MathF.Pow( 2f, 20f * x - 10f ) * 0.5f : (2f - MathF.Pow( 2f, -20f * x + 10f )) * 0.5f;
	}

	private static float EaseOutElastic( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		if ( x <= 0f ) return 0f;
		if ( x >= 1f ) return 1f;
		const float c4 = (2f * MathF.PI) / 3f;
		return MathF.Pow( 2f, -10f * x ) * MathF.Sin( (x * 10f - 0.75f) * c4 ) + 1f;
	}

	private void ResetWeaponTransformState( string newWeaponId )
	{
		_lastTransformWeaponId = newWeaponId ?? "";
		_addPos = Vector3.Zero;
		_addAng = Angles.Zero;
		_addPos2 = Vector3.Zero;
		_addAng2 = Angles.Zero;
		_weaponAng = Angles.Zero;
		_lerpCloseAnim = 0f;
		_wallTuck = 0f;
		_closeAnimDis = 40f;
		_pitchDamp = 0f;
		_lerpedPositioning = 1f;
		_lerpedAngle = 1f;
		_zoomAnimLerp = 0f;
		_playedAdsIn = false;
		_wasAimingCloth = false;
		_lastShootRealTime = -10f;
		_shootAnimVal = 0f;
		_drawCycleStart = -10f;
		_drawCycleDur = 0f;
		_suppressorHeat = 0f;
		_hasDesiredTransform = false;
		_hasAnalyticalPose = false;
		_lastWeaponTransformAt = -10f;
		_tpikSprintAnim = 0f;
		_meleeVelAdd = Vector3.Zero;
		_meleeVelAddVel = Vector3.Zero;
		_meleeAddPosLerp = Vector3.Zero;
		_meleeAddAngLerp = Angles.Zero;
		_meleeImpactPos = Vector3.Zero;
		_meleeImpactAng = Angles.Zero;
		_pendingMeleeHitstop = false;
		_pendingMeleeHitstopCycle = 0f;
		_pendingMeleeHitstopDur = 0f;
		_pendingMeleeHitstopHard = false;
		_meleeHitstopAppliedForSwing = false;
		_meleeHardHitAppliedForSwing = false;
		_meleeWalkTime = 0f;
		_meleeWalkLerp = 0f;
		_gripHandLerp = 1f;
		_extinguisherLerpMode = 0f;
		_medHoldAnim = 0f;
		_meleeSuicideCutStart = -10f;
		_macheteShoveUntil = -10f;
		_wasMeleeSuiciding = false;
		_meleeThrowStart = -10f;
		_meleeThrowDur = 0f;
		_meleeThrowIsSpear = false;
		_matchStrikeUntil = -10f;
		DestroyHeldMatchVisual();
		_inspectAngVel = Angles.Zero;
		_inspectWepAng = Angles.Zero;
		_appliedGripBgSig = "";
		_legacyShellStart = 0f;
		_legacyShellDur = 0f;
		_lastLegacyShellUntil = 0f;
		_hammerWepPos = new Vector3( -2f, 4.5f, -11f );
		_hammerWepAng = new Angles( 14f, -90f, 90f );
		_sprintBlend = 0f;
		_suicideBlend = 0f;
		_recoilKickBack = 0f;
		_recoilKickPitch = 0f;
		_swingAnim = 0f;
		_fistsAnimSeq = "";
		_fistsAnimStart = -10f;
		_fistsPauseUntil = 0f;
		_fistsLastEvalTime = 0f;
		_fistsImpactPos = Vector3.Zero;
		_fistsImpactAng = Angles.Zero;
		_wasFistsRaised = false;
		_fistsBlockingAnim = 0f;
		_fistsBlockingR = Vector3.Zero;
		_fistsBlockingL = Vector3.Zero;
		_coolBlockAngR = Angles.Zero;
		_coolBlockAngL = Angles.Zero;
		_wasReloadingLocal = false;
		_magDroppedThisReload = false;
		_hasOldViewBob = false;
		_lastViewBobSeq = "";
		_firedAnimEvents.Clear();
		_pendingBoneRestores.Clear();
		_lastAnimEventSeq = "";
		_lastAnimEventEndTime = -1f;
		_drumSpinTarget = 0;
		_drumSpinAng = 0f;
		_lastDrumShotTime = -10f;
		if ( Networking.IsHost && InspectUntil > 0f )
		{
			InspectUntil = 0f;
			SyncedInspecting = false;
		}
		_localInspectUntil = 0f;
		_localShotgunReloadUntil = -10f;
		_localReloadStartTime = -10f;
		if ( _laserDotGo.IsValid() ) _laserDotGo.Enabled = false;
		if ( _laserBeamGo.IsValid() ) _laserBeamGo.Enabled = false;
		if ( _laserGlareGo.IsValid() ) _laserGlareGo.Enabled = false;
		if ( _knuckleGo.IsValid() ) _knuckleGo.Enabled = false;

		// Always keep _curExact synchronized to the newly active weapon, and clear stale previous-weapon rig/anim state
		// if BindWeaponAnimations has not yet bound this weapon (e.g. cold async load, fallback model, or switch to Hands).
		ZWeaponExactData.TryGet( _lastTransformWeaponId, out _curExact );
		if ( _boundAnimWeaponId != _lastTransformWeaponId )
		{
			_boundAnimWeaponId = "";
			_rigExact = null;
			_usingExactFake = false;
			_usingExactReal = false;
			_usingExactWorld = false;
			_anim.Unbind();
			if ( _exchangeGo.IsValid() ) _exchangeGo.Destroy();
			_exchangeGo = null;
			_exchangeMr = null;
			if ( _wepRenderer.IsValid() && _wepRenderer.SceneModel is not null )
			{
				_wepRenderer.SceneModel.ClearBoneOverrides();
				_wepRenderer.SceneModel.RenderingEnabled = true;
			}
		}
	}

	public float LastShootRealTime => _lastShootRealTime;
	public float LerpCloseAnim => _lerpCloseAnim;
	public Vector3 DesiredGunPos => _desiredPos;
	public Angles DesiredGunAng => _desiredAng;

	private static float GetAnimPosShoot2( float startTime, float span )
	{
		if ( span <= 0.0001f ) return 0f;
		return MathF.Max( startTime - Time.Now + span, 0f ) / span;
	}

	/// <summary>Exact homigrad_base GetAnimShoot2: 1.5*a^3 - a^2 (overshoots slightly negative on recovery!).</summary>
	public float GetAnimShoot2( float time, float weight = 2f )
	{
		float span = time * (MathF.Max( weight - 1f, 0.1f ) * 2f + 2f);
		float a = GetAnimPosShoot2( _lastShootRealTime, span );
		return 1.5f * a * a * a - a * a;
	}

	public string ComputeHoldType( ZPlayer ply )
	{
		var def = ply?.Inventory?.ActiveDef;
		if ( def is null || def.Category == ZWeaponCategory.Hands )
		{
			// Exact weapon_hands_sh.lua:1320-1372 & coolhands/init.lua:576-625
			if ( _grabbedBody.IsValid() || SyncedCarryActive ) return "normal";
			bool sprintingHands = ply is not null && ply.IsSprintingInput
				&& (ply.PlayerClass != ZPlayerClassId.Furry || !(ply.Organism?.BerserkActive ?? false) || ply.NetInputWalk)
				&& ply.PlayerClass != ZPlayerClassId.HeadcrabZombie;
			if ( sprintingHands ) return "normal";
			// Keep lower-body stance constant across raised & blocking fists (weapon_hands_sh.lua:1345 commented out HoldType swap; UpdateHandsTpik drives upper-body block guard)
			if ( FistsRaised ) return "fist";
			return "normal";
		}
		var ex = _curExact;
		if ( IsSuiciding )
			return def.Id is "weapon_hg_axe" or "weapon_hg_crowbar" or "weapon_hg_crowbar_gordon" ? "slam" : "normal";
		if ( def.Id == "weapon_hg_machete" )
			return _macheteShoveUntil > Time.Now ? "duel" : "melee";
		if ( def.Id == "weapon_handcuffs_key" )
			return (ply.Organism?.Handcuffed ?? false) ? "normal" : "slam";
		if ( def.IsFirearm )
		{
			string ht = !string.IsNullOrEmpty( ex?.HoldType ) ? ex.HoldType
				: (def.Category is ZWeaponCategory.Pistol ? "pistol"
					: def.Category is ZWeaponCategory.Revolver ? "revolver"
					: def.Category is ZWeaponCategory.SMG ? "smg"
					: def.Category is ZWeaponCategory.Shotgun ? "shotgun"
					: "rpg");
			// Exact sv_reload.lua:32: ReloadHold override while reloading (rpg/rebelrpg/winchester/doublebarrel -> "pistol", m4super/shotguns -> "ar2")
			if ( IsReloading || IsShotgunReloadActive )
			{
				string relHold = !string.IsNullOrEmpty( ex?.ReloadHold ) ? ex.ReloadHold : def.Id switch
				{
					"weapon_hg_rpg" or "weapon_hg_rebelrpg" or "weapon_winchester" or "weapon_doublebarrel_short" or "weapon_doublebarrel" => "pistol",
					"weapon_m4super" => "ar2",
					_ => null
				};
				if ( !string.IsNullOrEmpty( relHold ) ) ht = relHold;
			}
			float depDur = GetFirearmDeployDuration( def, _rigExact ?? _curExact );
			float depRemHt = GetDeployRemaining( depDur );
			if ( depRemHt > depDur * 0.5f ) ht = "normal";
			bool pistol = IsPistolHold( def, ex );
			int posture = (!pistol && ply.WeaponPosture is 7 or 8) ? 0 : ply.WeaponPosture;
			bool sprinting = IsWeaponSprinting( ply );
			if ( (pistol || (ex?.CanEpicRun ?? false)) && !IsReloading && (posture is 7 or 8 || sprinting || (pistol && posture == 9)) )
				ht = "slam";
			if ( ply.IsCrouching && ht.Equals( "rpg", StringComparison.OrdinalIgnoreCase ) )
				ht = "smg1";
			if ( pistol && _buttstockAttackTime - Time.Now > -0.5f )
				ht = "melee";
			if ( ply.IsRestingBipod )
				ht = "slam";
			return ht;
		}
		if ( !string.IsNullOrEmpty( ex?.HoldType ) ) return ex.HoldType;
		return def.Category switch
		{
			ZWeaponCategory.Melee => def.TwoHanded ? "melee2" : (def.IsBlunt ? "melee" : "knife"),
			ZWeaponCategory.Grenade => "grenade",
			_ => "slam"
		};
	}

	private static bool IsPistolHold( ZWeaponDef def, ZWeaponExact ex )
	{
		if ( ex is not null )
			return ex.IsPistol || string.Equals( ex.HoldType, "revolver", StringComparison.OrdinalIgnoreCase ) || string.Equals( ex.HoldType, "pistol", StringComparison.OrdinalIgnoreCase );
		return def?.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;
	}

	/// <summary>Exact homigrad_base SWEP:InUse() while faked (shared.lua:2157-2172) + natural firearm RMB aiming support.</summary>
	public bool IsFakeWeaponInUse( ZPlayer ply )
	{
		if ( !ply.IsValid() || ply.Fake?.IsFaked != true ) return true;
		if ( (ply.Organism?.Consciousness ?? 1f) < 0.4f ) return false;
		if ( ply.IsRestingBipod || IsReloading || IsShotgunReloadActive ) return true;
		if ( (ply.Inventory?.ActiveDef?.IsFirearm ?? false) && (ply.IsAiming || ply.NetInputAttack2) ) return true;
		return ZConVars.RagdollCombat ? !ply.NetInputUse : ply.NetInputUse;
	}

	private static bool IsWeaponSprinting( ZPlayer ply, bool ignoreAimToShoot = false )
	{
		bool faked = ply.Fake?.IsFaked == true;
		// Exact shared.lua:381,390-398: 3D velocity so standing jump impulse blocks mid-air shoot unless AllowJumpShoot
		float v2 = ply.GetVelocity().LengthSquared;
		bool isFast = v2 > 150f * 150f;
		bool onGround = ply.IsLocalHuman ? (ply.Controller?.IsOnGround ?? true) : ply.SyncedOnGround;
		if ( !ZConVars.AllowJumpShoot && !onGround && isFast && !faked ) return true;
		if ( !ignoreAimToShoot && ZConVars.AimToShoot > 0 && !faked && !ply.EffectiveAiming ) return true;
		return ply.IsSprintingInput && isFast && !faked;
	}

	/// <summary>Exact GetTrace (sh_bullet.lua:421,444,457-517) — drives bullet/FX origin &amp; direction from barrel/LocalMuzzlePos, NOT EyePos!</summary>
	public bool GetMuzzleTrace( ZPlayer ply, out Vector3 pos, out Angles ang, bool suppressorAdd = false )
	{
		var def = ply.Inventory?.ActiveDef;
		var rig = _rigExact ?? _curExact;
		bool hasSuppressorAtt = suppressorAdd
			&& (ply.Inventory?.ActiveBarrelId ?? "").Contains( "supressor", StringComparison.OrdinalIgnoreCase );
		if ( _hasDesiredTransform && rig is { HasLocalMuzzle: true } && (_usingExactFake || _usingExactWorld || _usingExactReal || _hasAnalyticalPose) )
		{
			(pos, ang) = ZMath.LocalToWorld( rig.LocalMuzzlePos, rig.LocalMuzzleAng, _baseGunPos, _baseGunAng );
			if ( hasSuppressorAtt ) pos += ang.ToRotation().Forward * 10f;
			return true;
		}
		if ( _wepRenderer.IsValid() && _wepRenderer.Model is not null && def?.IsFirearm == true )
		{
			var wtx = _wepModelGo.WorldTransform;
			var rotOff = _usingMountedModel ? GetModelRotOffset() : GetFallbackModelRotCorrection( _wepRenderer.Model );
			var aimRot = wtx.Rotation * rotOff.Inverse;
			pos = wtx.Position + aimRot * new Vector3( _gunMaxs.x, _gunCenter.y, _barrelZ );
			ang = aimRot.Angles();
			if ( hasSuppressorAtt ) pos += ang.ToRotation().Forward * 10f;
			return true;
		}
		var eye = ply.GetEyeTransform();
		pos = eye.Position + eye.Forward * 24f;
		ang = eye.Rotation.Angles();
		if ( hasSuppressorAtt ) pos += ang.ToRotation().Forward * 10f;
		return false;
	}

	private void ComputeDeterministicShotAdds(
		ZPlayer ply, ZWeaponDef def, ZWeaponExact rig, Angles eyeAng, bool isAiming, float lean, bool isCrouching, bool faked, bool pistol, bool sprinting,
		out Vector3 addPos, out Angles addAng, out Vector3 addPos2, out Angles addAng2, out float pitchDamp )
	{
		Vector3 prePos = Vector3.Zero;
		Angles preAng = Angles.Zero;
		Angles wepAngExtra = Angles.Zero;
		addPos2 = Vector3.Zero;
		addAng2 = Angles.Zero;

		var org = ply.Organism;
		float velLen = ply.GetVelocity().WithZ( 0f ).Length;
		float pitch = ZMath.NormalizeAngle( eyeAng.pitch );
		float weight = rig?.Weight > 0.05f ? rig.Weight : MathF.Max( def.Weight, 0.5f );

		// Broken / amputated arm offset on long gun
		if ( !pistol && org is not null && (org.LArm > 0.99f || org.RArm > 0.99f) )
		{
			prePos.y -= 12f * Math.Clamp( (-pitch + 75f) / 45f, 0.5f, 1f );
			prePos.x -= org.RArmAmputated ? -1f : 6f;
			prePos.z += (org.RArmAmputated ? -6f : 3f) * Math.Clamp( (-pitch + 75f) / 45f, 0.2f, 1f );
			if ( isAiming || ply.NetInputAttack2 ) { prePos.y += 8f; prePos.z -= 3f; }
		}

		// Posture offset (matching shooter's 1P barrel pose without cosmetic 3P zoom shift)
		int rawPosture = (!pistol && ply.WeaponPosture is 7 or 8) ? 0 : ply.WeaponPosture;
		if ( pistol && rawPosture >= 7 && (org?.RArmAmputated ?? false) ) rawPosture = 2;
		int posture = rawPosture;
		float lkRem = ply.LegKickUntil - Time.Now;
		bool legKicking = lkRem > 0f && lkRem < 1.5f;
		if ( !legKicking && sprinting && _buttstockAttackTime - Time.Now < -1f && !isAiming ) posture = 3;
		ApplyPosture( posture, rawPosture, pistol, isAiming, sprinting, IsReloading, 0f, IsSuiciding, pitch, velLen, isCrouching, rig, 0f, 0f, ref prePos, ref preAng, ref wepAngExtra );

		if ( isCrouching ) prePos.y -= 1f;

		bool huyPitch = (IsSuiciding && !faked) || sprinting || ((posture is 3 or 4) && !isAiming);
		bool reloadNoPitch = IsReloading && ((rig?.ReloadNoPitch ?? false) || def.Id is "weapon_ptrd" or "weapon_ptrd_fun_auto");
		pitchDamp = legKicking ? 0.5f : (huyPitch ? 0.65f : (reloadNoPitch ? 0.75f : 0f));

		addPos2.z += lean * 2f;

		// Deterministic physical recoil kick (no random jitter so shot-time barrel validation stays consistent)
		if ( def.Id != "weapon_slugcat" )
		{
			float mulHuy = (pistol || (rig?.PistolKinda ?? false)) ? 2f : (((posture == 1 && !isAiming) || posture is 7 or 8) ? 2f : 0.75f);
			float animPosMul = def.Id switch
			{
				"weapon_doublebarrel" or "weapon_doublebarrel_short" or "weapon_mp5" or "weapon_mp7" or "weapon_skorpion" or "weapon_tmp" or "weapon_uzi" or "weapon_vector" => 2f,
				"weapon_draco" => 1.5f,
				_ => 1f
			};
			float ap = GetAnimShoot2( 0.09f * mulHuy, weight ) * 0.15f * mulHuy * MathF.Min( _lastForce / 40f, 3f ) * (_lastNumBullet * 3f) * animPosMul;
			float shit = 0.2f * mulHuy;
			float ap3 = GetAnimShoot2( shit, weight ) / shit;
			float nbFactor = _lastNumBullet > 1 ? _lastNumBullet : (rig?.NumBullet ?? 3);
			float shit2 = (1f / weight) * (nbFactor / 3f) * 0.5f;
			addPos2 -= (preAng + wepAngExtra + addAng2).ToRotation().Forward * (ap * 9f);
			addPos2.y += MathF.Sin( ap3 ) * shit2;
			addPos2.x -= MathF.Sin( ap3 ) * shit2;
			addAng2.yaw -= MathF.Sin( ap3 ) * 2f * shit2;
			bool hasPodkid = rig?.Podkid.HasValue == true || pistol;
			float podkid = hasPodkid ? (rig?.Podkid ?? 1f) : 0f;
			if ( hasPodkid && MathF.Abs( podkid ) > 0.0001f )
			{
				float a2 = GetAnimShoot2( 0.05f * mulHuy, weight );
				addAng2 += new Angles( -5f * a2 * podkid, 20f * a2 * podkid, 10f * a2 * podkid );
				addPos2.y -= a2 * podkid;
			}
		}

		addPos = prePos;
		addAng = preAng + wepAngExtra;
	}

	/// <summary>
	/// Immediately recomputes the firearm physical barrel pose from fresh shot-time state.
	/// Eliminates 1-frame flick lag on clients and evaluates exact ZWeaponExactData barrel math
	/// even on headless dedicated servers where no GMod worldmodel .vmdl is mounted.
	/// </summary>
	public bool RefreshFirearmPoseForShot( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, Angles eyeAng, bool isAiming, float lean, bool isCrouching, out Vector3 muzzlePos, out Vector3 muzzleDir )
	{
		muzzlePos = Vector3.Zero;
		muzzleDir = Vector3.Forward;
		if ( !ply.IsValid() || def is not { IsFirearm: true } )
		{
			var fbEye = ply.IsValid() ? ply.GetEyeTransform() : global::Transform.Zero;
			muzzlePos = fbEye.Position + fbEye.Forward * 24f;
			muzzleDir = fbEye.Forward.LengthSquared > 1e-4f ? fbEye.Forward.Normal : Vector3.Forward;
			return false;
		}

		var rig = _rigExact ?? _curExact;
		if ( rig is null && ZWeaponExactData.TryGet( def.Id, out var ex ) )
		{
			rig = ex;
			_curExact = ex;
		}

		bool faked = ply.Fake?.IsFaked == true;
		bool isLocal = ply.IsLocalHuman;
		var fakeHeadRot = (faked && ply.Fake.IsValid()) ? ply.Fake.GetHeadTransform().Rotation : Rotation.Identity;
		var eyePos = (faked && ply.Fake.IsValid()) ? ply.GetHgEyePos( fakeHeadRot.Angles() ) : ply.GetHgEyePos( eyeAng );
		_aimAnchorPos = eyePos;
		_aimAnchorAng = eyeAng;

		if ( rig is { HasLocalMuzzle: true } )
		{
			bool pistol = IsPistolHold( def, rig );
			bool fakeInUse = IsFakeWeaponInUse( ply ) || (faked && isAiming);
			bool sprinting = IsWeaponSprinting( ply );
			bool useLiveClientAdds = !Application.IsDedicatedServer && (_usingExactFake || _usingExactWorld)
				&& _hasDesiredTransform && (Time.Now - _lastWeaponTransformAt) < 0.08f && isLocal;

			Vector3 addPos;
			Angles addAng;
			Vector3 addPos2;
			Angles addAng2;
			float pitchDamp;

			if ( useLiveClientAdds )
			{
				addPos = _addPos;
				addAng = _addAng;
				addPos2 = _addPos2;
				addAng2 = _addAng2;
				pitchDamp = _pitchDamp;
			}
			else
			{
				ComputeDeterministicShotAdds( ply, def, rig, eyeAng, isAiming, lean, isCrouching, faked, pistol, sprinting,
					out addPos, out addAng, out addPos2, out addAng2, out pitchDamp );
			}

			int effPosture = (!pistol && ply.WeaponPosture is 7 or 8) ? 0 : ply.WeaponPosture;
			float pt = Time.Now / 20f;
			float pm = effPosture is 7 or 8 ? 2f : 1f;
			float swayYaw = 4f * MathF.Cos( pt ) * MathF.Sin( pt - 2f ) * MathF.Cos( pt + 1f ) * pm;
			float swayPitch = 2f * MathF.Sin( pt ) * MathF.Sin( pt - 5f ) * MathF.Cos( pt + 15f ) * pm;
			float localRollExtra = isLocal ? (ply.PosDiff3.y * -4f - ply.ViewPunch2.yaw * 0.25f) : 0f;

			Vector3 pos;
			Angles wepAng;
			if ( faked && ply.Fake.IsValid() )
			{
				var aimRot = isLocal ? ply.LocalEyeRotation : eyeAng.ToRotation();
				pos = eyePos - aimRot.Up * 1f;
				var headRefRot = (fakeHeadRot * Rotation.FromAxis( Vector3.Right, 12f )).Normal;
				float limDeg = fakeInUse ? (isAiming ? 75f : 60f) : 0f;
				Vector3 headFwd = headRefRot.Forward;
				Vector3 aimFwd = aimRot.Forward;
				float cosAng = Math.Clamp( Vector3.Dot( headFwd, aimFwd ), -1f, 1f );
				float angDeg = MathF.Acos( cosAng ) * (180f / MathF.PI);
				if ( angDeg > limDeg && angDeg > 0.001f )
				{
					Vector3 axis = Vector3.Cross( headFwd, aimFwd );
					if ( axis.LengthSquared > 1e-6f )
						aimRot = (Rotation.FromAxis( axis.Normal, limDeg - angDeg ) * aimRot).Normal;
					else
						aimRot = headRefRot;
				}
				float fakeSwayMul = isAiming ? 0.35f : 1f;
				var wepRot = (aimRot * new Angles( swayPitch * fakeSwayMul, swayYaw * fakeSwayMul, localRollExtra ).ToRotation()
					* Rotation.FromAxis( Vector3.Forward, 90f )).Normal;
				wepAng = wepRot.Angles();
			}
			else
			{
				pos = eyePos - eyeAng.WithRoll( 0f ).ToRotation().Up * 1f;
				wepAng = ZMath.NormalizeAngles( eyeAng.ToRotation().Forward.EulerAngles.WithRoll( 0f ) );
				wepAng.pitch = ZMath.ApproachAngle( wepAng.pitch, 0f, wepAng.pitch * pitchDamp );
				wepAng.roll = eyeAng.roll + 90f;
				wepAng.yaw += swayYaw;
				wepAng.pitch = Math.Clamp( wepAng.pitch + swayPitch, -90f, 90f );
				wepAng.roll += localRollExtra;
			}

			var rhBase = rig.RHPos == Vector3.Zero ? new Vector3( 7f, -7f, 5f ) : rig.RHPos;
			var gp = isLocal
				? new Vector3( Math.Clamp( ZConVars.GunOriginX, -4f, 4f ), -Math.Clamp( ZConVars.GunOriginY, -4f, 4f ), Math.Clamp( ZConVars.GunOriginZ, -4f, 4f ) )
				: Vector3.Zero;
			if ( isLocal && effPosture is 7 or 8 && !IsReloading ) gp.x = 1f;
			Vector3 gpWorld = gp.LengthSquared > 0.0001f
				? ((faked ? ply.LocalEyeRotation : wepAng.ToRotation().Forward.EulerAngles.ToRotation()) * gp)
				: Vector3.Zero;
			var wPos = (rig.WorldPos == Vector3.Zero && def.Id != "weapon_taser") ? new Vector3( 13f, -0.3f, 3.4f ) : rig.WorldPos;

			void EvalPose( Vector3 extraPos2, Angles extraAng2, out Vector3 outBasePos, out Angles outBaseAng )
			{
				var (dp1, da1) = ZMath.LocalToWorld( rhBase + addPos + addPos2 + extraPos2, addAng + addAng2 + extraAng2, pos, wepAng );
				var da1Rot = (da1.ToRotation() * Rotation.FromAxis( Vector3.Forward, 90f )).Normal;
				da1 = da1Rot.Angles();
				dp1 += gpWorld + da1Rot.Up * 1f;
				var (bp, ba) = ZMath.LocalToWorld( wPos, rig.WorldAng, dp1, da1 );
				ba = (ba.ToRotation() * Rotation.FromAxis( Vector3.Forward, 180f )).Angles();
				outBasePos = bp;
				outBaseAng = ba;
			}

			EvalPose( Vector3.Zero, Angles.Zero, out var basePos, out var baseAng );

			// On server/headless, apply instantaneous wall-tuck check (client live adds already include wall-tuck)
			if ( !useLiveClientAdds && !sprinting && (!faked || fakeInUse) && !IsSuiciding && Scene.IsValid() )
			{
				var (mRaw, mRawAng) = ZMath.LocalToWorld( rig.LocalMuzzlePos, rig.LocalMuzzleAng, basePos, baseAng );
				var backDir = -mRawAng.ToRotation().Forward;
				float along = Math.Clamp( Vector3.Dot( eyePos - mRaw, backDir ), 0f, 70f );
				var ptBack = mRaw + backDir * along;
				float closeDis = MathF.Max( along, 1f );
				var wTr = IgnoreSelf( Scene.Trace.Ray( ptBack, mRaw ), ply )
					.WithoutTags( "effect", "trigger", "pickup", "localweapon", "weapon" ).Run();
				bool hitWall = wTr.Hit && !(faked && wTr.Normal.z > 0.7f && wTr.Fraction > 0.45f);
				float closeVal = hitWall ? MathF.Min( 1f - wTr.Fraction, pistol ? 0.71f : 0.4f ) : 0f;
				if ( faked && isAiming ) closeVal *= 0.35f;
				if ( closeVal > 0.001f )
				{
					var closePos = new Vector3( -closeVal * closeDis, closeVal * -12.5f, closeVal * 2.5f );
					var closeAng = new Angles( 0f, 0f, -closeVal * 35f );
					EvalPose( closePos, closeAng, out basePos, out baseAng );
				}
			}

			_baseGunPos = basePos;
			_baseGunAng = baseAng;
			_hasDesiredTransform = true;
			_hasAnalyticalPose = true;

			var (mPos, mAng) = ZMath.LocalToWorld( rig.LocalMuzzlePos, rig.LocalMuzzleAng, basePos, baseAng );
			var mDir = mAng.ToRotation().Forward;
			if ( mDir.LengthSquared > 1e-4f )
			{
				muzzlePos = mPos;
				muzzleDir = mDir.Normal;
				return true;
			}
		}

		if ( _wepRenderer.IsValid() && _wepRenderer.Model is not null && _wepModelGo.IsValid() )
		{
			if ( GetMuzzleTrace( ply, out var lmPos, out var lmAng ) )
			{
				muzzlePos = lmPos;
				muzzleDir = lmAng.ToRotation().Forward.Normal;
				return true;
			}
		}

		var fallbackRot = (faked && isLocal) ? ply.LocalEyeRotation : eyeAng.ToRotation();
		muzzlePos = eyePos + fallbackRot.Forward * 24f;
		muzzleDir = fallbackRot.Forward.Normal;
		return false;
	}

	/// <summary>
	/// Host/Admin debug helper returning the live firearm muzzle origin, barrel direction, and anti-wall-clip bullet spawn point.
	/// Mirrors FirePrimary's exact bulletSrc computation.
	/// </summary>
	public bool TryGetDebugMuzzle( out Vector3 muzzlePos, out Vector3 muzzleDir, out Vector3 bulletSrc, out bool wallClipped )
	{
		muzzlePos = Vector3.Zero;
		muzzleDir = Vector3.Forward;
		bulletSrc = Vector3.Zero;
		wallClipped = false;

		var ply = Player;
		if ( !ply.IsValid() || !Scene.IsValid() || ply.Inventory?.ActiveDef?.IsFirearm != true )
			return false;

		GetMuzzleTrace( ply, out muzzlePos, out var muzzleAng, suppressorAdd: false );
		muzzleDir = muzzleAng.ToRotation().Forward;
		if ( !float.IsFinite( muzzlePos.x ) || !float.IsFinite( muzzlePos.y ) || !float.IsFinite( muzzlePos.z ) || muzzleDir.LengthSquared < 1e-4f )
			return false;
		muzzleDir = muzzleDir.Normal;

		var eye = ply.GetEyeTransform();
		var (_, backPt, _) = ZMath.DistanceToLine( muzzlePos, muzzlePos - muzzleDir * 50f, eye.Position );
		var clipTr = IgnoreSelf( Scene.Trace.Ray( backPt, muzzlePos ), ply )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		wallClipped = clipTr.Hit;
		bulletSrc = clipTr.Hit
			? (clipTr.Distance > 2.5f ? (clipTr.HitPosition - clipTr.Direction * 2.5f) : backPt)
			: muzzlePos;
		return true;
	}

	/// <summary>Exact SWEP:GetZoomPos (cl_camera.lua:53-110) including attachment offsetView swizzle & DistanceToLine slide.</summary>
	public bool GetZoomPos( ZPlayer ply, Vector3 eyePos, out Vector3 posZoom, out Angles ang2 )
	{
		var rig = _rigExact;
		if ( !_hasDesiredTransform || rig is null || !rig.HasZoomPos || (!_usingExactFake && !_usingExactWorld) )
		{
			posZoom = eyePos;
			ang2 = ply.LocalEyeAngles;
			return false;
		}
		GetMuzzleTrace( ply, out _, out ang2 );
		if ( TryGetAttachmentCameraOverride( ang2, out var attZoom ) )
		{
			posZoom = attZoom;
		}
		else
		{
			(posZoom, _) = ZMath.LocalToWorld( rig.ZoomPos, Angles.Zero, _baseGunPos, ang2 );
		}

		var a2r = ang2.ToRotation();
		if ( IsUsingOptic && !UsingBackupSight )
		{
			posZoom = posZoom - a2r.Forward * (_addPos2.x * 0.5f) + a2r.Forward * 1f;
		}
		else
		{
			// While faked, project onto un-recoiled head-clamped aim axis (never Podkid-jumping a2r.Forward!) so ADS stays steady during recoil
			var aimFwd = (ply.Fake?.IsFaked ?? false)
				? (_hasFakeUnrecoiledAimRot ? _fakeUnrecoiledAimRot.Forward : ply.LocalEyeRotation.Forward)
				: ply.LocalEyeRotation.Forward;
			var (_, _, dist) = ZMath.DistanceToLine( posZoom, posZoom + aimFwd, eyePos );
			posZoom += a2r.Forward * (dist - 1f);
		}
		return true;
	}

	private bool CanAdsNow( ZPlayer ply, ZWeaponDef def, ZWeaponExact rig, bool isLocal, bool faked, bool pistol )
	{
		if ( def is not { IsFirearm: true } ) return false;
		if ( isLocal && DebugForceAds ) return true;
		if ( !ply.EffectiveAiming || IsReloading || IsShotgunReloadActive || IsSuiciding ) return false;
		if ( _buttstockAttackTime - Time.Now >= -1f ) return false;
		if ( !faked && _lerpCloseAnim * _closeAnimDis >= 3f ) return false;
		if ( faked && !IsFakeWeaponInUse( ply ) ) return false;
		if ( !faked && !(ply.IsLocalHuman ? (ply.Controller?.IsOnGround ?? true) : ply.SyncedOnGround) ) return false;
		var org = ply.Organism;
		if ( !pistol && org is not null && (org.LArm > 0.99f || org.RArm > 0.99f) ) return false;
		return true;
	}

	private void ComputeAdditionalValues( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, ZWeaponExact rig, bool isLocal, bool faked, float dt )
	{
		Vector3 prePos = Vector3.Zero;
		Angles preAng = Angles.Zero;
		_addPos2 = Vector3.Zero;
		_addAng2 = Angles.Zero;
		_weaponAng = Angles.Zero;

		var org = ply.Organism;
		bool pistol = IsPistolHold( def, rig );
		bool zoom = CanAdsNow( ply, def, rig, isLocal, faked, pistol );
		bool sprinting = IsWeaponSprinting( ply );
		float velLen = ply.GetVelocity().WithZ( 0f ).Length;
		bool onGround = ply.IsLocalHuman ? (ply.Controller?.IsOnGround ?? true) : ply.SyncedOnGround;
		float pitch = ZMath.NormalizeAngle( (isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles).pitch );
		float ergo = rig?.Ergonomics > 0.01f ? rig.Ergonomics : Math.Clamp( def.Ergonomics, 0.4f, 2f );
		float weight = rig?.Weight > 0.05f ? rig.Weight : MathF.Max( def.Weight, 0.5f );
		float gpY = ZConVars.GunOriginY;
		float gpZ = ZConVars.GunOriginZ;

		// 1. 3P zoom shift
		if ( !isLocal && zoom ) { prePos.y = 1f - gpZ; prePos.z = -0.5f; }

		// 2. Broken / amputated arm on long gun (shared.lua:1770)
		if ( !pistol && org is not null && (org.LArm > 0.99f || org.RArm > 0.99f) )
		{
			prePos.y -= 12f * Math.Clamp( (-pitch + 75f) / 45f, 0.5f, 1f );
			prePos.x -= org.RArmAmputated ? -1f : 6f;
			prePos.z += (org.RArmAmputated ? -6f : 3f) * Math.Clamp( (-pitch + 75f) / 45f, 0.2f, 1f );
			if ( ply.NetInputAttack2 ) { prePos.y += 8f; prePos.z -= 3f; }
		}

		// 3. Deploy blend (shared.lua:1790 — clock-skew-safe on remote clients; #590/#591)
		float deployDur = GetFirearmDeployDuration( def, rig );
		float depRem = GetDeployRemaining( deployDur );
		if ( depRem > 0f )
		{
			float val = Math.Clamp( depRem * 10f / deployDur, 0f, 10f );
			prePos.y -= val * 1.5f;
			prePos.x -= val * 2f * (pistol ? 0.5f : 0.75f);
			preAng.pitch += val * 4f;
			preAng.yaw -= val * 9f;
			preAng.roll -= val * 9f;
		}

		// 3b. Attachment equip 1.0s sine tuck (shared.lua:1822-1831)
		float attRem = _lastAttChangeTime + 1f - Time.Now;
		if ( attRem > 0f )
		{
			float apAtt = 1f - Math.Clamp( attRem, 0f, 1f );
			if ( apAtt > 0.5f ) apAtt = 1f - apAtt;
			apAtt = ZMath.InOutSine( apAtt );
			preAng.yaw -= apAtt * 80f;
			preAng.pitch += apAtt * 80f;
			preAng.roll -= apAtt * 80f;
			prePos.x -= apAtt * 10f;
			prePos.y -= apAtt * 20f;
		}

		// 4. Local ADS tuck bump + universal ADS cloth foley + rifle uni_ads_in/out (shared.lua:1446-1464, 1833-1850)
		if ( !Application.IsDedicatedServer )
		{
			if ( zoom && !_wasAimingCloth )
			{
				_wasAimingCloth = true;
				PlayRawSourceSound( "pwb2/weapons/p90/cloth3.wav", ply.GetEyeTransform().Position, 0.35f, 1f );
			}
			else if ( !zoom && _wasAimingCloth )
			{
				_wasAimingCloth = false;
				PlayRawSourceSound( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", ply.GetEyeTransform().Position, 0.35f, 1f );
			}
		}
		float k = MathF.Min( 1f, ZMath.InOutCubic( _adsK ) );
		if ( isLocal && zoom )
		{
			_zoomAnimLerp = ZMath.LerpFT( 0.05f, _zoomAnimLerp, (k > 0.2f && k < 0.6f) ? 1f : 0f, dt );
			float eb = ZMath.InOutBack( _zoomAnimLerp );
			prePos.x += eb * 3f;
			preAng.roll += eb * 2f;
			if ( k > 0.7f && k < 0.75f )
			{
				var p = new Angles( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -1f, 1f ) ) * (ZConVars.CoolCamera ? 1f : 0.2f);
				ply.AddCameraPunch( p );
				ply.AddGunPunch( p * -1f );
			}
			if ( k > 0.6f && !_playedAdsIn && !pistol )
			{
				_playedAdsIn = true;
				PlayRawSourceSound( $"weapons/universal/uni_ads_in_0{Game.Random.Int( 1, 6 )}.wav", ply.GetEyeTransform().Position, 0.22f, 1f );
			}
		}
		else
		{
			_zoomAnimLerp = ZMath.LerpFT( 0.05f, _zoomAnimLerp, 0f, dt );
			if ( k < 0.75f && _playedAdsIn && !pistol )
			{
				_playedAdsIn = false;
				PlayRawSourceSound( "weapons/universal/uni_ads_out_01.wav", ply.GetEyeTransform().Position, 0.18f, 1f );
			}
		}

		// Cancel inspect on ADS, sprint, reload, or combat inputs (sh_anim.lua:506-509)
		bool inspecting = IsInspecting && !zoom && !sprinting && !IsReloading && !IsShotgunReloadActive
			&& !ply.NetInputAttack1 && !ply.NetInputAttack2;
		if ( IsInspecting && !inspecting )
		{
			if ( Networking.IsHost ) { InspectUntil = 0f; SyncedInspecting = false; }
			else _localInspectUntil = 0f;
		}

		// 5. Postures 0..9 (shared.lua:1553-1705, 1854-1858)
		int rawPosture = (!pistol && ply.WeaponPosture is 7 or 8) ? 0 : ply.WeaponPosture;
		if ( pistol && rawPosture >= 7 && (org?.RArmAmputated ?? false) ) rawPosture = 2;
		int posture = rawPosture;
		float reloadFrac = IsReloading ? Math.Clamp( 1f - GetReloadRemaining() / MathF.Max( ReloadDuration, 0.1f ), 0f, 1f ) : 0f;
		if ( !inspecting )
		{
			float lkRem = ply.LegKickUntil - Time.Now;
			bool legKicking = lkRem > 0f && lkRem < 1.5f;
			if ( !legKicking && sprinting && _buttstockAttackTime - Time.Now < -1f && !zoom ) posture = 3;
			ApplyPosture( posture, rawPosture, pistol, zoom, sprinting, IsReloading, reloadFrac, IsSuiciding, pitch, velLen, ply.IsCrouching, rig, gpY, gpZ, ref prePos, ref preAng, ref _weaponAng );
			if ( legKicking && !pistol && !zoom )
			{
				float lk = ZMath.InSine( Math.Clamp( lkRem, 0f, 1f ) );
				prePos = Vector3.Lerp( prePos, new Vector3( 12f, -8f, 1f ), lk );
				preAng = ZMath.SlerpAngles( preAng, new Angles( 80f, 120f, 70f ), lk );
			}
		}

		// 6. Suicide pose — 1P vs 3P separation & 1.0s ramp (shared.lua:1860-1893)
		if ( IsSuiciding )
		{
			float amt = Math.Clamp( SuicideElapsed, 0f, 1f );
			bool isLocal1P = isLocal && !ZConVars.ThirdPerson && !ZConVars.GoProMode;
			if ( pistol )
			{
				prePos = (isLocal1P ? new Vector3( -5f, -5f, 3f ) : new Vector3( -6f, -4f, 2f )) * amt;
				preAng = (isLocal1P ? new Angles( 32f, 105f, 20f ) : new Angles( 20f, 110f, -10f )) * amt;
			}
			else
			{
				prePos = (isLocal1P ? new Vector3( 14f, -22f, 0f ) : new Vector3( 2f, -19f, -1f )) * amt;
				preAng = (isLocal1P ? new Angles( 14f, 118f, 90f ) : new Angles( 15f, 100f, 90f )) * amt;
			}
		}

		// 7. Buttstock bash swing (exact shared.lua:1895-1949 -> unsmoothed _addPos2/_addAng2)
		float bsDur = 0.3f * (MathF.Max( 0f, weight - 3f ) * 0.2f + 1f);
		float bsRem = _buttstockAttackTime - Time.Now + bsDur * 2f;
		if ( bsRem > 0f )
		{
			float prog = 1f - Math.Clamp( bsRem, 0f, bsDur * 2f ) / bsDur;
			float apBs = prog > 0f ? ZMath.InOutSine( 1f - prog ) : ZMath.OutBack( 1f + prog );
			float apBs2 = MathF.Max( 0f, apBs - 0.9f ) / 0.2f;
			if ( !pistol )
			{
				_addAng2.pitch += 140f * apBs;
				_addAng2.yaw += 30f * apBs;
				_addAng2.roll -= 90f * apBs;
				_addPos2.x += 10f * apBs;
				_addPos2.y += 3f * apBs;
				_addPos2.z -= 5f * apBs2;
			}
			else
			{
				_addAng2.yaw += 140f * apBs - 90f * apBs2;
				_addPos2.x += -5f * apBs + 10f * apBs2;
				_addPos2.y += 10f * apBs - 10f * apBs2;
				_addPos2.z += 1f * apBs;
			}
			if ( ply.Retarget.IsValid() )
			{
				float bsBoneDur = 0.4f * (MathF.Max( 0f, weight - 3f ) * 0.2f + 1f) * Math.Clamp( (180f - (org?.Stamina ?? 180f)) / 90f, 1f, 1.5f );
				float bProg = 1f - Math.Clamp( (_buttstockAttackTime - Time.Now + bsBoneDur * 2f), 0f, bsBoneDur * 2f ) / bsBoneDur;
				float bEase = ZMath.InOutSine( bProg > 0f ? (1f - bProg) : (1f + bProg) );
				ply.Retarget.SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, 0f, bEase * 25f ), "buttstockattack", 0.0001f, dt );
				ply.Retarget.SetBoneLayer( "head", Vector3.Zero, new Angles( 0f, 0f, -bEase * 25f ), "buttstockattack", 0.0001f, dt );
			}
		}

		// 8. Legacy reload & inspect keyframe weapon angles (sh_anim.lua:517-588, sh_reload.lua:352 + legacy shell-reload #454 #3)
		if ( !_usingExactFake && rig is not null && TryGetLegacyReloadProgress( out float legRelPart ) )
		{
			float ep = EaseInOutQuad( legRelPart );
			preAng += SampleKeyAng( rig.ReloadAnimWepAng, ep );
		}
		else if ( inspecting && rig?.InspectAnimWepAng is { Length: > 1 } )
		{
			float it = EaseInOutQuad( 1f - Math.Clamp( GetInspectRemaining() / 5f, 0f, 1f ) );
			var oldInspectAng = _inspectWepAng;
			var targetAng = SampleKeyAng( rig.InspectAnimWepAng, it );
			_inspectWepAng = targetAng + _inspectAngVel;
			_inspectAngVel += (_inspectWepAng - oldInspectAng) * (1f / 75f);
			_inspectAngVel *= 0.99f;
			_weaponAng += _inspectWepAng;
			if ( isLocal )
			{
				var vpAdd = _inspectWepAng * (1f / 600f);
				vpAdd.roll = vpAdd.pitch;
				ply.AddGunPunch( vpAdd );
				ply.AddCameraPunch( vpAdd );
			}
		}
		else
		{
			_inspectAngVel = Angles.Zero;
			_inspectWepAng = Angles.Zero;
		}

		// 9. Walk / sprint bob & breathing (shared.lua:1954-2023)
		float walk = Math.Clamp( MathF.Round( velLen ) / 100f, 0f, 1f ) * (sprinting ? 2f : 1f);
		float huy = Time.Now * 6.6f;
		float lena = (velLen / 150f) * (onGround ? 1f : 0.1f);
		float bx = MathF.Cos( huy ) * MathF.Sin( huy ) * walk * 1.5f * (ZConVars.GoProMode ? 2f : 1f);
		float by = MathF.Sin( huy ) * walk * 1.5f;
		prePos.y -= walk * lena + bx * 0.25f * (lena * 3f);
		prePos.z -= by * 0.25f * lena;
		prePos.x -= MathF.Sin( huy ) * MathF.Sin( huy ) * walk * lena;
		preAng.yaw += bx * 4f * lena;
		preAng.pitch -= by * 2f * lena;
		preAng.roll -= by * 3f * lena;
		if ( isLocal && onGround && !IsReloading && !pistol && !(rig?.CanEpicRun ?? false) )
		{
			float rm = velLen / MathF.Max( ZConVars.MoveRunSpeed, 1f );
			prePos.z -= by * rm;
			preAng.pitch += by * 2f * rm;
			preAng.roll += by * 6f * rm;
		}
		if ( isLocal && velLen > 10f )
			ply.AddGunPunch( new Angles( bx / 300f, by / 300f, 0f ) );
		if ( isLocal )
			_addAng2.roll += ply.AngleDiff.yaw * 0.5f;

		float bt = Time.Now * 0.5f;
		float breathScale = org is { HoldingBreath: true } ? 0.1f : 1f;
		prePos.y += MathF.Cos( bt ) * MathF.Sin( bt - 2f ) * MathF.Cos( bt + 1f ) * breathScale;
		prePos.z += MathF.Sin( bt ) * MathF.Sin( bt ) * MathF.Cos( bt + 1f ) * 0.7f * breathScale;
		if ( ply.IsCrouching ) prePos.y -= 1f;

		// 10. Pitch damping (incl. ReloadNoPitch), Spine1 torso pullback & lean (shared.lua:2028-2044)
		bool huyPitch = (IsSuiciding && !(ply.Fake?.IsFaked ?? false)) || sprinting || ((posture is 3 or 4) && !zoom);
		bool reloadNoPitch = IsReloading && ((rig?.ReloadNoPitch ?? false) || def?.Id is "weapon_ptrd" or "weapon_ptrd_fun_auto");
		float targetPitchDamp = ply.LegKickUntil > Time.Now ? 0.5f : (huyPitch ? 0.65f : (reloadNoPitch ? 0.75f : 0f));
		_pitchDamp = MathX.Lerp( _pitchDamp, targetPitchDamp, ZMath.LerpFrameTime( 0.001f, dt ) );
		if ( !huyPitch && ply.TryGetBoneWorld( "ValveBiped.Bip01_Spine1", out var sp1Tx, out _ ) )
		{
			var aimFwd = (isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles).ToRotation().Forward;
			float dot = MathF.Min( (Vector3.Dot( sp1Tx.Rotation.Forward, aimFwd ) + 0.5f) * 4f, 0f );
			_addPos2.x += dot * -2f;
		}
		_addPos2.z += (isLocal ? ply.LocalLean : ply.LeanAmount) * 2f;

		// 11. Physical recoil kick via GetAnimShoot2 (shared.lua:2051-2077; skip norecoil weapons like weapon_slugcat)
		if ( def?.Id != "weapon_slugcat" )
		{
			float mulHuy = (pistol || (rig?.PistolKinda ?? false)) ? 2f : (((posture == 1 && !zoom) || posture is 7 or 8) ? 2f : 0.75f);
			float animPosMul = def?.Id switch
			{
				"weapon_doublebarrel" or "weapon_doublebarrel_short" or "weapon_mp5" or "weapon_mp7" or "weapon_skorpion" or "weapon_tmp" or "weapon_uzi" or "weapon_vector" => 2f,
				"weapon_draco" => 1.5f,
				_ => 1f
			};
			float ap = GetAnimShoot2( 0.09f * mulHuy, weight ) * 0.15f * mulHuy * MathF.Min( _lastForce / 40f, 3f ) * (_lastNumBullet * 3f) * animPosMul;
			float shit = 0.2f * mulHuy;
			float ap3 = GetAnimShoot2( shit, weight ) / shit;
			float nbFactor = _lastNumBullet > 1 ? _lastNumBullet : (_curExact?.NumBullet ?? 3);
			float shit2 = (1f / weight) * (nbFactor / 3f) * 0.5f;
			_addPos2 -= (_addAng + _addAng2).ToRotation().Forward * (ap * 9f);
			_addPos2.y += MathF.Sin( ap3 ) * shit2;
			_addPos2.x -= MathF.Sin( ap3 ) * shit2;
			_addAng2.yaw -= MathF.Sin( ap3 ) * 2f * shit2;
			if ( MathF.Abs( ap3 ) > 0.01f ) _addPos2 += ZMath.VectorRand( -0.07f, 0.07f ) * (ap3 * shit2);
			bool hasPodkid = rig?.Podkid.HasValue == true || pistol;
			float podkid = hasPodkid ? (rig?.Podkid ?? 1f) : 0f;
			if ( hasPodkid && MathF.Abs( podkid ) > 0.0001f )
			{
				float a2 = GetAnimShoot2( 0.05f * mulHuy, weight );
				_addAng2 += new Angles( -5f * a2 * podkid, 20f * a2 * podkid, 10f * a2 * podkid );
				_addPos2.y -= a2 * podkid;
			}
		}

		// 11b. Pump/bolt-action cycle dip & tilt (GetAnimPos_Draw, shared.lua:2079-2101)
		if ( _drawCycleDur > 0.05f && Time.Now < _drawCycleStart + _drawCycleDur )
		{
			float animpos = Math.Clamp( (Time.Now - _drawCycleStart) / _drawCycleDur, 0f, 1f );
			float sin = 1f - animpos;
			if ( sin >= 0.5f ) sin = 1f - sin;
			sin = ZMath.InOutBack( sin * 1.5f );
			_addPos2.y -= sin * 5f;
			_addAng2.pitch += sin * 5f;
			_addAng2.yaw += sin * 10f;
			if ( isLocal )
				ply.AddGunPunch( new Angles( -sin / 50f, sin / 50f, 0f ) );
		}

		// 12. Ergonomics smoothing (shared.lua:2107-2108)
		float recMul = org?.ComputeRecoilMultiplier() ?? 1f;
		float speedAdd = Math.Clamp( 1f / MathF.Max( recMul, 0.1f ), 0.5f, 1.5f );
		float sm = Math.Clamp( ZMath.LerpFrameTime( 0.001f, dt ) * ergo * speedAdd, 0f, 1f );
		if ( _seedDeployOffsetOnNextFrame )
		{
			_seedDeployOffsetOnNextFrame = false;
			_addPos = new Vector3( -20f * (pistol ? 0.5f : 0.75f), -15f, 0f );
			_addAng = new Angles( 40f, -90f, -90f );
		}
		_addPos = Vector3.Lerp( _addPos, prePos, sm );
		_addAng = Angles.Lerp( _addAng, preAng + _weaponAng, sm );
	}

	/// <summary>
	/// Exact CloseAnim wall-tuck (sh_anim.lua:238-312) evaluated against the CURRENT frame's un-tucked muzzle
	/// so tracing never feeds back on its own pullback (zero 2-frame wall-bounce oscillation).
	/// </summary>
	private void UpdateCloseAnim( ZPlayer ply, ZWeaponExact rig, bool pistol, Vector3 untuckedBasePos, Angles untuckedBaseAng, float dt )
	{
		if ( IsSuiciding )
		{
			_lerpCloseAnim = 0f;
			_wallTuck = 0f;
			return;
		}

		Vector3 muzPos;
		Angles muzAng;
		if ( rig is { HasLocalMuzzle: true } )
			(muzPos, muzAng) = ZMath.LocalToWorld( rig.LocalMuzzlePos, rig.LocalMuzzleAng, untuckedBasePos, untuckedBaseAng );
		else
		{
			muzPos = untuckedBasePos + untuckedBaseAng.ToRotation().Forward * 24f;
			muzAng = untuckedBaseAng;
		}

		// Exact GLua util.DistanceToLine segment clamp [0, 70] so muzzle behind eyePos never traces backwards (sh_anim.lua:288-309)
		var backDir = -muzAng.ToRotation().Forward;
		float along = Math.Clamp( Vector3.Dot( _aimAnchorPos - muzPos, backDir ), 0f, 70f );
		var pt = muzPos + backDir * along;
		_closeAnimDis = MathF.Max( along, 1f );

		var trace = Scene.Trace.Ray( pt, muzPos )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "effect", "trigger", "pickup", "localweapon", "weapon" );
		if ( ply.Fake?.RagdollObject.IsValid() == true )
			trace = trace.IgnoreGameObjectHierarchy( ply.Fake.RagdollObject );
		var tr = trace.Run();

		// While faked/prone, ignore shallow floor grazing so lying prone never folds the rifle -16 HU into your face during ADS
		bool faked = ply.Fake?.IsFaked == true;
		bool hitWall = tr.Hit && !(faked && tr.Normal.z > 0.7f && tr.Fraction > 0.45f);
		float targetClose = hitWall ? MathF.Min( 1f - tr.Fraction, pistol ? 0.71f : 0.4f ) : 0f;
		if ( faked && ply.EffectiveAiming ) targetClose *= 0.35f;
		float cRate = _lerpCloseAnim > targetClose ? ZMath.LerpFrameTime( 0.01f, dt ) : ZMath.LerpFrameTime( 1e-13f, dt );
		_lerpCloseAnim = MathX.Lerp( _lerpCloseAnim, targetClose, cRate );
		_wallTuck = _lerpCloseAnim;
	}

	private static void ApplyPosture( int posture, int rawPosture, bool pistol, bool zoom, bool sprinting, bool reloading, float reloadFrac, bool suiciding, float pitch, float velLen, bool ducking, ZWeaponExact rig, float gpY, float gpZ, ref Vector3 pos, ref Angles ang, ref Angles wepAng )
	{
		switch ( posture )
		{
			case 1 when !zoom:
				if ( pistol ) { pos += new Vector3( -4f, -3f, 0f ); ang += new Angles( 2f, 5f, -20f ); }
				else
				{
					float a = Math.Clamp( -pitch / 65f, -1f, 1f );
					if ( a >= -0.95f && a <= 0.8f )
					{
						pos.y -= 9f * Math.Clamp( (-pitch + 75f) / 45f, 0.5f, 1f );
						pos.x += -2f + 6f * Math.Clamp( (pitch - 25f) / 25f, 0f, 1f );
						pos.z += 1.5f * Math.Clamp( (-pitch + 75f) / 45f, 0.2f, 1f );
						pos.y += MathF.Max( 10f * a, 0f );
						pos.x += 5f * a;
						ang += new Angles( 3f, 5f, -4f );
					}
				}
				break;
			case 2:
				ang.roll -= 15f; pos.z -= 6f + gpY;
				if ( !pistol ) { pos.x += 2f; pos.y += 1f; ang.pitch -= 2f; }
				break;
			case 3 when !zoom:
				// Exact shared.lua:1619-1624: runmul=1 on posture 3 / AimToShoot; denominator RunSpeed; damp by 1-sin(pi*reload) during reload
				float rm = (rawPosture == 3 || (ZConVars.AimToShoot > 0 && !zoom) || !sprinting)
					? 1f
					: Math.Clamp( velLen / MathF.Max( ZConVars.MoveRunSpeed, 1f ), 0f, 1f );
				if ( reloading )
					rm *= 1f - MathF.Sin( Math.Clamp( reloadFrac, 0f, 1f ) * MathF.PI );
				if ( pistol || (rig?.CanEpicRun ?? false) )
				{
					var ep = (rig is not null && rig.EpicRunPos != Vector3.Zero) ? rig.EpicRunPos : new Vector3( 2f, 6f, 6f );
					pos.y -= (3f + ep.z - 6f) * rm;
					pos.x -= (-7f + ep.y + 3f + 3f * Math.Clamp( -pitch / 20f, -1f, 0f )) * rm;
					pos.z += (3f + ep.x - 2f) * rm;
					ang += new Angles( 5f, 65f, 0f ) * rm;
				}
				else
				{
					pos.y -= 1f * rm;
					pos.x -= (1f + 3f * Math.Clamp( -pitch / 20f, -1f, 0f )) * rm;
					pos.z += 3f * rm;
					pos += new Vector3( -5f, -6f, -3f ) * rm;
					ang += (new Angles( -30f, -25f, 30f ) + new Angles( 20f, 10f, 0f ) + new Angles( 45f, 45f, -25f )) * rm;
				}
				break;
			case 4 when !zoom:
				if ( pistol ) { pos += new Vector3( -3f + 5f * Math.Clamp( pitch / 20f, -0.5f, 0.5f ), -7f, 1f ); ang += new Angles( 5f, -30f, 0f ); }
				else { pos += new Vector3( -2f - 5f * Math.Clamp( -pitch / 20f, 0f, 0.5f ), -8f, 1f ); ang += ducking ? new Angles( 40f, 10f, -30f ) : new Angles( 40f, -30f, -40f ); }
				break;
			case 5:
				pos.z -= 1f + gpY; ang.roll -= 20f;
				break;
			case 6 when !zoom:
				if ( pistol ) { pos += new Vector3( 0f, -2f, 6f - gpY ); ang.roll += 10f; }
				else { pos += new Vector3( 5f, -2f, 6f - gpY ); ang.pitch += 12f; }
				break;
			case 7 when pistol && !reloading && !suiciding:
				if ( !zoom ) wepAng.roll -= 60f;
				break;
			case 8 when pistol && !reloading && !suiciding:
				if ( !zoom ) wepAng.roll -= 10f;
				break;
			case 9 when !zoom:
				if ( pistol ) { pos += new Vector3( -4f, 14f - gpZ, 3f ); ang.roll -= 70f; }
				else { pos += new Vector3( 3f, 14f - gpZ, 3f ); ang += new Angles( 2f, -10f, -50f ); }
				break;
		}
	}

	/// <summary>
	/// Unified 1P/3P weapon positioning & live .zanim evaluation + TPIK hand push.
	/// Called from ZPlayer.OnPreRender AFTER PrepareBasePose and BEFORE UpdateLocalCamera & FinalizeIkAndPush.
	/// </summary>
	public void UpdateWeaponTransform( ZPlayer ply )
	{
		if ( !ply.IsValid() ) return;
		var ret = ply.Retarget;
		var inv = ply.Inventory;
		inv?.EnsureClientSynced();
		var def = inv?.ActiveDef;
		var item = inv?.ActiveItem;
		bool alive = (ply.Organism?.Alive ?? false) && !(ply.Organism?.Otrub ?? false);
		bool faked = ply.Fake?.IsFaked == true;
		bool isLocal = ply.IsLocalHuman;
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );

		// Cleanly reset all transient transform/recoil/closeAnim/melee/hands/anim-event state on weapon switch
		string curWid = def?.Id ?? "";
		if ( curWid != _lastTransformWeaponId )
		{
			ResetWeaponTransformState( curWid );
			if ( Networking.IsHost && def is not null )
			{
				bool swPistol = IsPistolHold( def, _rigExact ?? _curExact );
				if ( (!swPistol && ply.WeaponPosture is 7 or 8) || !def.IsFirearm )
					ply.WeaponPosture = 0;
				else if ( swPistol && ply.WeaponPosture >= 7 && (ply.Organism?.RArmAmputated ?? false) )
					ply.WeaponPosture = 2;
			}
		}
		if ( _rigExact is null )
			_usingExactWorld = false;

		// Track attachment changes for 1.0s sine equip tuck & suppressor heat reset (shared.lua:1822-1831)
		string curO = inv?.ActiveOpticId ?? "";
		string curB = inv?.ActiveBarrelId ?? "";
		string curG = inv?.ActiveGripId ?? "";
		string curL = inv?.ActiveLaserId ?? "";
		if ( !_hasLastAttChange || _lastAttOptic != curO || _lastAttBarrel != curB || _lastAttGrip != curG || _lastAttLaser != curL )
		{
			bool hadSig = _hasLastAttChange && curWid == _lastTransformWeaponId;
			string prevBarrel = _lastAttBarrel;
			_hasLastAttChange = true;
			_lastAttOptic = curO;
			_lastAttBarrel = curB;
			_lastAttGrip = curG;
			_lastAttLaser = curL;
			if ( hadSig )
			{
				_lastAttChangeTime = Time.Now;
				if ( curB != prevBarrel ) _suppressorHeat = 0f;
			}
		}

		// Sync carry-drag state from host so non-host 1P and all 3P observers render carry TPIK (cl_tpik.lua:1465-1525)
		if ( Networking.IsHost )
		{
			bool carryingNow = alive && !faked && _grabbedBody.IsValid();
			if ( SyncedCarryActive != carryingNow ) SyncedCarryActive = carryingNow;
			if ( carryingNow )
			{
				bool twoHands = _grabbedBody.Mass > 15f;
				if ( SyncedCarryTwoHands != twoHands ) SyncedCarryTwoHands = twoHands;
				SyncedCarryWorldPos = _grabbedBody.WorldTransform.PointToWorld( _grabLocalOffset );
			}
		}

		if ( ret.IsValid() )
		{
			ret.RightIkEnabled = false;
			ret.LeftIkEnabled = false;
			ret.WeaponFingerSource = null;
			ret.WeaponLiveWorldBones = null;
			ret.HoldPoseL = "";
			ret.HoldPoseR = "";
			ret.CurlGripR = false;
			ret.CurlGripL = false;
			ret.IsFiring = ply.NetInputAttack1 || Time.Now - _lastShotTime < 0.08f;
			ret.IsFirearm = def?.IsFirearm == true;
			ret.IsExactFake = _usingExactFake;
			ret.IsReloading = IsReloading || IsShotgunReloadActive;
			ret.StupidGun = def?.Id is "weapon_doublebarrel" or "weapon_doublebarrel_short"
				or "weapon_glock17" or "weapon_glock18c" or "weapon_glock26"
				or "weapon_ks23" or "weapon_m590a1" or "weapon_pl15"
				or "weapon_px4beretta" or "weapon_remington870";
			ret.DesiredWeaponPos = Vector3.Zero;
		}

		// Note: UpdateHolsteredWeapons( ply ) runs once right after FinalizeIkAndPush() in ZPlayer.PreBonesUpdate (0-frame lag, no duplicate pass!)

		// Tick reload sound/event timeline on host & clients
		if ( alive && def is { IsFirearm: true } )
			TickReloadTimeline( ply, def, item );

		// Step Spray / EyeSpray integration (sh_spray.lua)
		if ( isLocal && alive && def is { IsFirearm: true } )
			StepSpray( ply, dt );

		// Hands mode (weapon_hands_sh / weapon_hg_coolhands)
		if ( alive && !faked && def?.Category == ZWeaponCategory.Hands )
		{
			if ( _wepModelGo.IsValid() ) _wepModelGo.Enabled = false;
			DisableLaserVisuals();
			DestroyHeldMatchVisual();
			_hasDesiredTransform = false;
		_hasAnalyticalPose = false;
		_lastWeaponTransformAt = -10f;
			UpdateHandsTpik( ply, ret, def.Id, isLocal, dt );
			ApplyCarryDragTpik( ply, ret, true );
			ApplyZManipOverlay( ply, ret, isLocal );
			UpdateBrassKnuckles( ply, ret, inv, true );
			return;
		}
		if ( _knuckleGo.IsValid() ) _knuckleGo.Enabled = false;

		if ( !_wepModelGo.IsValid() || !_wepRenderer.IsValid() )
		{
			if ( faked && ply.Fake.IsValid() )
				ply.Fake.SetVisualTpikTargets( false, global::Transform.Zero, false, global::Transform.Zero );
			DisableLaserVisuals();
			DestroyHeldMatchVisual();
			return;
		}
		bool visible = alive && def is not null && def.Category != ZWeaponCategory.Hands;
		if ( !visible )
		{
			_wepModelGo.Enabled = false;
			if ( faked && ply.Fake.IsValid() )
				ply.Fake.SetVisualTpikTargets( false, global::Transform.Zero, false, global::Transform.Zero );
			DisableLaserVisuals();
			DestroyHeldMatchVisual();
			_hasDesiredTransform = false;
		_hasAnalyticalPose = false;
		_lastWeaponTransformAt = -10f;
			return;
		}

		var eyeAng = isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
		// While faked, anchor eyePos to canonical ragdoll head/eyes frame matching ZPlayer.Camera.cs (0.00 HU camera-to-weapon ADS offset)
		var fakeHeadRot = (faked && ply.Fake.IsValid()) ? ply.Fake.GetHeadTransform().Rotation : Rotation.Identity;
		var eyePos = (faked && ply.Fake.IsValid()) ? ply.GetHgEyePos( fakeHeadRot.Angles() ) : ply.GetHgEyePos( eyeAng );
		_aimAnchorPos = eyePos;
		_aimAnchorAng = eyeAng;

		bool setRhIk = _rigExact?.SetRH ?? true;
		bool setLhIk = _rigExact?.SetLH ?? true;
		bool pistol = IsPistolHold( def, _rigExact );

		// ADS blend
		bool wantAds = CanAdsNow( ply, def, _rigExact, isLocal, faked, pistol );
		float ergo = _rigExact?.Ergonomics > 0.01f ? _rigExact.Ergonomics : Math.Clamp( def.Ergonomics, 0.5f, 1.5f );
		float deployDur = GetFirearmDeployDuration( def, _rigExact ?? _curExact );
		bool canAdsWithDeploy = wantAds && GetDeployRemaining( deployDur ) <= 0f;
		_adsK = MathX.Lerp( _adsK, canAdsWithDeploy ? 1f : 0f, Math.Clamp( ergo * dt * 2f, 0f, 1f ) );
		_adsBlend = MathF.Min( 1f, ZMath.InOutCubic( _adsK ) );
		_swingAnim = _swingAnim.LerpTo( 0f, dt * 10f );

		Transform[] liveBones = null;

		if ( def.IsFirearm && _rigExact is not null && (_usingExactFake || _usingExactWorld) )
		{
			// Exact homigrad_base WorldModel_Transform + PosAngChanges (both WorldModelFake and non-fake WorldModel firearms)
			ComputeAdditionalValues( ply, def, item, _rigExact, isLocal, faked, dt );
			bool fakeInUse = IsFakeWeaponInUse( ply );
			int effPosture = (!pistol && ply.WeaponPosture is 7 or 8) ? 0 : ply.WeaponPosture;
			float pt = Time.Now / 20f;
			float pm = effPosture is 7 or 8 ? 2f : 1f;
			float swayYaw = 4f * MathF.Cos( pt ) * MathF.Sin( pt - 2f ) * MathF.Cos( pt + 1f ) * pm;
			float swayPitch = 2f * MathF.Sin( pt ) * MathF.Sin( pt - 5f ) * MathF.Cos( pt + 15f ) * pm;
			float localRollExtra = isLocal ? (ply.PosDiff3.y * -4f - ply.ViewPunch2.yaw * 0.25f) : 0f;

			Vector3 pos;
			Angles wepAng;
			if ( faked && ply.Fake.IsValid() )
			{
				// Roll-respecting camera-up shift + gimbal-free quaternion cone clamp around ragdoll Head1 (zero zenith flip, zero double-roll!)
				var aimRot = isLocal ? ply.LocalEyeRotation : eyeAng.ToRotation();
				pos = eyePos - aimRot.Up * 1f;
				var headRefRot = (fakeHeadRot * Rotation.FromAxis( Vector3.Right, 12f )).Normal;
				float limDeg = fakeInUse ? (wantAds ? 75f : 60f) : 0f;
				Vector3 headFwd = headRefRot.Forward;
				Vector3 aimFwd = aimRot.Forward;
				float cosAng = Math.Clamp( Vector3.Dot( headFwd, aimFwd ), -1f, 1f );
				float angDeg = MathF.Acos( cosAng ) * (180f / MathF.PI);
				if ( angDeg > limDeg && angDeg > 0.001f )
				{
					Vector3 axis = Vector3.Cross( headFwd, aimFwd );
					if ( axis.LengthSquared > 1e-6f )
						aimRot = (Rotation.FromAxis( axis.Normal, limDeg - angDeg ) * aimRot).Normal;
					else
						aimRot = headRefRot;
				}
				_fakeUnrecoiledAimRot = aimRot;
				_hasFakeUnrecoiledAimRot = true;
				float fakeSwayMul = wantAds ? 0.35f : 1f;
				var wepRot = (aimRot * new Angles( swayPitch * fakeSwayMul, swayYaw * fakeSwayMul, localRollExtra ).ToRotation()
					* Rotation.FromAxis( Vector3.Forward, 90f )).Normal;
				wepAng = wepRot.Angles();
			}
			else
			{
				_hasFakeUnrecoiledAimRot = false;
				pos = eyePos - eyeAng.WithRoll( 0f ).ToRotation().Up * 1f;
				// Exact sh_worldmodel.lua:174: strip eyeAng.roll (ply:GetAimVector():Angle()) before applying eyeAng.roll + 90f once
				wepAng = ZMath.NormalizeAngles( eyeAng.ToRotation().Forward.EulerAngles.WithRoll( 0f ) );
				wepAng.pitch = ZMath.ApproachAngle( wepAng.pitch, 0f, wepAng.pitch * _pitchDamp );
				wepAng.roll = eyeAng.roll + 90f;
				wepAng.yaw += swayYaw;
				wepAng.pitch = Math.Clamp( wepAng.pitch + swayPitch, -90f, 90f );
				wepAng.roll += localRollExtra;
			}

			// Seamless idle-to-aim blend in fake ragdoll: 0f = resting directly in physics R_Hand (0.00 HU detached float), 1f = ready/ADS!
			bool shouldAim = !faked || fakeInUse;
			float fakeLerpRate = shouldAim ? 0.22f : 0.14f;
			_lerpedPositioning = faked ? ZMath.LerpFT( fakeLerpRate, _lerpedPositioning, shouldAim ? 1f : 0f, dt ) : 1f;
			_lerpedAngle = faked ? ZMath.LerpFT( fakeLerpRate, _lerpedAngle, shouldAim ? 1f : 0f, dt ) : 1f;
			Transform rhTx = global::Transform.Zero;
			bool hasFakeRh = faked && ply.TryGetBoneWorld( "ValveBiped.Bip01_R_Hand", out rhTx, out _ );
			Transform rhLocalModel = global::Transform.Zero;
			bool hasFakeRhModelBone = hasFakeRh && _usingExactFake && _lerpedPositioning < 0.999f
				&& _wepRenderer.Model is { } fwm && _anim.ModelSpaceBones is { Length: > 0 } fMsb
				&& TryFindNormalizedBone( fwm, fMsb, "ValveBiped.Bip01_R_Hand", out rhLocalModel );

			var rhBase = _rigExact.RHPos == Vector3.Zero ? new Vector3( 7f, -7f, 5f ) : _rigExact.RHPos;
			var gp = new Vector3( Math.Clamp( ZConVars.GunOriginX, -4f, 4f ), -Math.Clamp( ZConVars.GunOriginY, -4f, 4f ), Math.Clamp( ZConVars.GunOriginZ, -4f, 4f ) );
			if ( effPosture is 7 or 8 && !IsReloading ) gp.x = 1f;
			Vector3 gpWorld = gp.LengthSquared > 0.0001f ? ((faked ? (isLocal ? ply.LocalEyeRotation : eyeAng.ToRotation()) : wepAng.ToRotation().Forward.EulerAngles.ToRotation()) * gp) : Vector3.Zero;
			Vector3 suicideJitter = Vector3.Zero;
			if ( IsSuiciding && ply.Organism.IsValid() )
			{
				float trAmt = 0.05f * Math.Clamp( (ply.Organism.Heartbeat - 70f) / 50f, 0f, 1f ) * Math.Clamp( SuicideElapsed, 0f, 1f );
				suicideJitter = ZMath.VectorRand( -trAmt, trAmt );
			}
			var wPos = (_rigExact.WorldPos == Vector3.Zero && def.Id != "weapon_taser") ? new Vector3( 13f, -0.3f, 3.4f ) : _rigExact.WorldPos;

			void ComputeExactGunPose( Vector3 extraPos, Angles extraAng, out Vector3 outHandPos, out Angles outHandAng, out Vector3 outBasePos, out Angles outBaseAng )
			{
				var (dp1, da1) = ZMath.LocalToWorld( rhBase + _addPos + _addPos2 + extraPos, _addAng + _addAng2 + extraAng, pos, wepAng );
				var da1Rot = (da1.ToRotation() * Rotation.FromAxis( Vector3.Forward, 90f )).Normal;
				da1 = da1Rot.Angles();
				dp1 += gpWorld + suicideJitter + da1Rot.Up * 1f;
				outHandPos = dp1;
				outHandAng = da1;
				if ( hasFakeRh && !hasFakeRhModelBone )
				{
					// Non-fake WorldModel fallback (or frame 0 before ModelSpaceBones): blend cleanly to physics R_Hand with zero eyeRoll spin
					outHandPos = Vector3.Lerp( rhTx.Position, dp1, _lerpedPositioning );
					outHandAng = Rotation.Slerp( rhTx.Rotation, da1Rot, _lerpedAngle ).Normal.Angles();
				}
				var (bp, ba) = ZMath.LocalToWorld( wPos, _rigExact.WorldAng, outHandPos, outHandAng );
				ba = (ba.ToRotation() * Rotation.FromAxis( Vector3.Forward, 180f )).Angles();
				outBasePos = bp;
				outBaseAng = ba;
			}

			// Evaluate un-tucked pose first, then CloseAnim wall-tuck without self-feedback oscillation
			ComputeExactGunPose( Vector3.Zero, Angles.Zero, out var dPos, out var dAng, out var basePos, out var baseAng );
			bool sprint = IsWeaponSprinting( ply );
			UpdateCloseAnim( ply, _rigExact, pistol, basePos, baseAng, dt );
			if ( !sprint && shouldAim && _lerpCloseAnim > 0.001f )
			{
				var closePos = new Vector3( -_lerpCloseAnim * _closeAnimDis, _lerpCloseAnim * -12.5f, _lerpCloseAnim * 2.5f );
				var closeAng = new Angles( 0f, 0f, -_lerpCloseAnim * 35f );
				_addPos2 += closePos;
				_addAng2 += closeAng;
				ComputeExactGunPose( Vector3.Zero, Angles.Zero, out dPos, out dAng, out basePos, out baseAng );
			}

			_handPos = dPos;
			_handAng = dAng;
			_baseGunPos = basePos;
			_baseGunAng = baseAng;

			Vector3 finalPos;
			Angles finalAng;
			float sc;
			if ( _usingExactFake )
			{
				(finalPos, finalAng) = ZMath.LocalToWorld( _rigExact.FakePos, _rigExact.FakeAng, basePos, baseAng );
				sc = _rigExact.FakeScale > 0.05f ? _rigExact.FakeScale : 1f;
				if ( hasFakeRhModelBone )
				{
					// Exact 0.00 HU grip-to-physics-hand lock when idle (!E) + smooth raise/lower transition without detached floating!
					var idleRot = (rhTx.Rotation * rhLocalModel.Rotation.Inverse).Normal;
					var idlePos = rhTx.Position - idleRot * (rhLocalModel.Position * sc);
					finalPos = Vector3.Lerp( idlePos, finalPos, _lerpedPositioning );
					var finalRot = Rotation.Slerp( idleRot, finalAng.ToRotation(), _lerpedAngle ).Normal;
					finalAng = finalRot.Angles();
					var invBaseRot = (finalRot * _rigExact.FakeAng.ToRotation().Inverse).Normal;
					_baseGunPos = finalPos - invBaseRot * _rigExact.FakePos;
					_baseGunAng = invBaseRot.Angles();
				}
			}
			else
			{
				finalPos = basePos;
				finalAng = baseAng;
				sc = _rigExact.ModelScale > 0.05f ? _rigExact.ModelScale : 1f;
			}

			// Exact sh_worldmodel.lua:738-756: interpolate deploy from holstered sling -> ready pose via InOutExpo
			float fullDepDur = GetFirearmDeployDuration( def, _rigExact );
			float depRem = GetDeployRemaining( fullDepDur );
			if ( depRem > 0f && !_rigExact.ShouldntDrawHolstered && TryComputeHolsteredTransform( ply, _rigExact, _usingExactFake, out var hWepPos, out var hWepAng ) )
			{
				float depLerp = EaseInOutExpo( Math.Clamp( 1f - (depRem / fullDepDur) * 1.2f, 0f, 1f ) );
				finalPos = Vector3.Lerp( hWepPos, finalPos, depLerp );
				finalAng = ZMath.SlerpAngles( hWepAng, finalAng, depLerp );
				if ( !_usingExactFake )
				{
					_baseGunPos = finalPos;
					_baseGunAng = finalAng;
					var flipRot = finalAng.ToRotation() * Rotation.FromAxis( Vector3.Forward, 180f );
					var hdRot = flipRot * _rigExact.WorldAng.ToRotation().Inverse;
					_handPos = finalPos - hdRot * wPos;
					_handAng = hdRot.Angles();
				}
			}

			_desiredPos = finalPos;
			_desiredAng = finalAng;
			_hasDesiredTransform = true;
			_lastWeaponTransformAt = Time.Now;

			_wepModelGo.Enabled = true;
			_wepModelGo.WorldPosition = finalPos;
			_wepModelGo.WorldRotation = finalAng.ToRotation();
			_wepModelGo.WorldScale = sc;
			_wepRenderer.RenderType = ModelRenderer.ShadowRenderType.On;

			var wepWorldTx = new Transform( finalPos, finalAng.ToRotation(), sc );
			if ( _anim.Bank is not null )
				liveBones = EvaluateWeaponAnim( ply, def, item, wepWorldTx );

			// Left hand IK gating (sh_worldmodel.lua:158-165, sh_utility.lua:1349 first-half deploy LH disable)
			setLhIk = !pistol || !IsSuiciding;
			setLhIk = !ply.IsRestingBipod && (!(effPosture is 7 or 8 || ((pistol || _rigExact.CanEpicRun) && sprint && !(ply.Organism?.RArmAmputated ?? false)) || (pistol && effPosture == 9) || (pistol && IsSuiciding)) || (IsReloading && setLhIk));
			if ( depRem > fullDepDur * 0.5f ) setLhIk = false;
			if ( pistol && _buttstockAttackTime - Time.Now > -0.5f ) setLhIk = false;
			if ( faked && (!fakeInUse || (ply.Fake?.IsGrabbingLeft ?? false)) && !IsReloading ) setLhIk = false;

			AlignAttachmentsExact( ply, def, wepWorldTx );
		}
		else if ( _usingExactReal && _rigExact is not null )
		{
			Vector3 pos;
			Angles ang;
			var er = eyeAng.ToRotation();
			var hp = _rigExact.HoldPos;
			float sc = (_rigExact.ModelScale2 > 0.05f ? _rigExact.ModelScale2 : 1f);

			string fakeHandBone = (!_rigExact.SetRH && _rigExact.SetLH) ? "ValveBiped.Bip01_L_Hand" : "ValveBiped.Bip01_R_Hand";
			if ( faked && !IsFakeWeaponInUse( ply ) && ply.TryGetBoneWorld( fakeHandBone, out var fakeHandTx, out _ ) )
			{
				// Exact weapon_melee.lua:295-327 / weapon_tpik_base.lua:185-193: align viewmodel active hand bone onto ragdoll hand (#454 #7)
				var ragHandTx = fakeHandTx.WithScale( 1f );
				if ( def.Category == ZWeaponCategory.Grenade )
					ragHandTx = ragHandTx.ToWorld( new Transform( new Vector3( 2f, 0f, 0f ), Rotation.Identity ) );
				Transform vmRootTx = ragHandTx;
				if ( _wepRenderer.Model is { } rwm && _anim.ModelSpaceBones is { Length: > 0 } msb
					&& TryFindNormalizedBone( rwm, msb, fakeHandBone, out var handLocal ) )
				{
					var rootRot = (ragHandTx.Rotation * handLocal.Rotation.Inverse).Normal;
					vmRootTx = new Transform( ragHandTx.Position - rootRot * (handLocal.Position * sc), rootRot );
				}
				pos = vmRootTx.Position;
				ang = vmRootTx.Rotation.Angles();
			}
			else if ( def.Category == ZWeaponCategory.Melee || string.Equals( _rigExact.Base, "weapon_melee", StringComparison.OrdinalIgnoreCase ) )
			{
				// Exact weapon_melee.lua:397-522 (incl. weapon_hg_extinguisher inheriting weapon_melee, #454 #2)
				var vel = ply.GetVelocity();
				bool onGround = ply.IsLocalHuman ? (ply.Controller?.IsOnGround ?? true) : ply.SyncedOnGround;
				float velLenLerp = _meleeVelAdd.Length;
				_meleeWalkLerp = ZMath.LerpFT( 0.1f, _meleeWalkLerp, velLenLerp * 200f, dt );
				float walk = Math.Clamp( _meleeWalkLerp / 200f, 0f, 1f );
				_meleeWalkTime += walk * dt * 7f * (onGround ? 1f : 0f);
				_meleeVelAddVel = ZMath.LerpVectorFT( 0.9f, _meleeVelAddVel * 0.99f, -vel * 0.01f, dt );
				_meleeVelAdd = ZMath.LerpVectorFT( 0.03f, _meleeVelAdd, _meleeVelAddVel, dt );

				Vector3 addP = Vector3.Zero;
				Angles addA = Angles.Zero;
				if ( ply.IsCrouching ) addP.z -= 2f;
				bool inMeleeThrow = _meleeThrowDur > 0.01f && Time.Now >= _meleeThrowStart && Time.Now < _meleeThrowStart + _meleeThrowDur;
				if ( inMeleeThrow )
				{
					float te = Time.Now - _meleeThrowStart;
					if ( te < _meleeThrowReleaseDelay )
					{
						float u = Math.Clamp( te / MathF.Max( _meleeThrowReleaseDelay, 0.05f ), 0f, 1f );
						float back = MathF.Sin( Math.Clamp( u * 1.4f, 0f, 1f ) * MathF.PI ) * (1f - u);
						float whip = u * u;
						if ( _meleeThrowIsSpear )
						{
							addP += new Vector3( -6f * back + 11f * whip, -2.5f * (1f - whip), 4.5f * (1f - whip * 0.5f) );
							addA += new Angles( -10f * back + 6f * whip, 5f * (1f - whip), -8f * (1f - whip) );
						}
						else
						{
							addP += new Vector3( -5f * back + 9f * whip, -3f * (1f - whip), 6f * back + 2f - 5f * whip );
							addA += new Angles( -32f * back + 38f * whip, -6f * (1f - whip), -14f * (1f - whip) );
						}
					}
					else
					{
						float f = Math.Clamp( (te - _meleeThrowReleaseDelay) / MathF.Max( _meleeThrowDur - _meleeThrowReleaseDelay, 0.05f ), 0f, 1f );
						float holdF = 1f - EaseInOutQuad( f );
						if ( _meleeThrowIsSpear )
						{
							addP += new Vector3( 11f * holdF, 0f, 2f * holdF - 2f * (1f - holdF) );
							addA += new Angles( 6f * holdF, 0f, 0f );
						}
						else
						{
							addP += new Vector3( 9f * holdF, 0f, -3f * holdF );
							addA += new Angles( 38f * holdF, 0f, 0f );
						}
					}
				}
				else if ( IsBlocking || (IsMeleeThrowable( def.Id ) && ply.NetInputAttack2 && !_meleeInAttack) )
				{
					ApplyMeleeCustomBlockAnim( def.Id, _anim.CurrentName, ref addP, ref addA );
				}
				if ( ply.LegKickUntil > Time.Now + 0.1f )
					addA.pitch -= MathF.Min( MathF.Max( ZMath.NormalizeAngle( eyeAng.pitch ), 0f ), 25f );

				var wtr = Scene.Trace.Ray( eyePos, eyePos + er.Forward * 40f )
					.IgnoreGameObjectHierarchy( ply.GameObject ).WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "localweapon", "weapon" ).Run();
				if ( wtr.Hit ) addP.x -= 20f * MathF.Max( 0.5f - wtr.Fraction, 0f );
				if ( IsSuiciding )
				{
					if ( _rigExact.SuicidePos != Vector3.Zero )
					{
						addP = _rigExact.SuicidePos;
						addA = _rigExact.SuicideAng;
					}
					if ( ply.NetInputAttack1 && _meleeSuicideCutStart < SuicideStartTime )
						_meleeSuicideCutStart = Time.Now;
					if ( _curExact?.SuicideNoLH == true ) setLhIk = false;
				}
				else
				{
					// Keep short cut-throat follow-through when transitioning out of suicide on click
					if ( _wasMeleeSuiciding && ply.NetInputAttack1 && _meleeSuicideCutStart < SuicideStartTime )
						_meleeSuicideCutStart = Time.Now;
				}
				_wasMeleeSuiciding = IsSuiciding;
				if ( def.Id == "weapon_hg_machete" && _macheteShoveUntil > Time.Now )
					setLhIk = true;

				float addLerp = inMeleeThrow ? 0.55f : 0.06f;
				_meleeAddPosLerp = ZMath.LerpVectorFT( addLerp, _meleeAddPosLerp, addP, dt );
				_meleeAddAngLerp = ZMath.LerpAngleFT( addLerp, _meleeAddAngLerp, addA, dt );
				// Consume pending contact-apex hitstop BEFORE root transform + EvaluateWeaponAnim + PushTpikToRetarget so Cycle, _meleeImpactPos, _exchangeGo, AND TPIK hands freeze atomically on the exact same rendered frame (#534)
				TryConsumePendingMeleeHitstop( ply );
				// Hold subtle forward bite steady during the contact dead-stop, then release smoothly into pullback/follow-through (#522/#529)
				if ( Time.Now >= _anim.PauseUntil )
				{
					_meleeImpactPos = ZMath.LerpVectorFT( 0.14f, _meleeImpactPos, Vector3.Zero, dt );
					_meleeImpactAng = ZMath.LerpAngleFT( 0.14f, _meleeImpactAng, Angles.Zero, dt );
				}

				Vector3 bobPos = Vector3.Zero;
				Angles bobAng = Angles.Zero;
				if ( isLocal )
				{
					float huy = _meleeWalkTime;
					float bx = MathF.Cos( huy ) * MathF.Sin( huy ) * walk + MathF.Cos( Time.Now * 5f ) * walk * MathF.Sin( Time.Now * 2f ) * 0.5f;
					float by = MathF.Sin( huy ) * walk + MathF.Sin( Time.Now * 5f ) * walk * MathF.Cos( Time.Now * 4f ) * 0.5f;
					var ad = ply.AngleDiff;
					bobPos.z = bx * 2f * velLenLerp * 0.3f - velLenLerp + ad.pitch * 2f;
					bobPos.y = by * 2f * velLenLerp * 0.3f - ad.yaw * 2f;
					bobPos.x = ZMath.NormalizeAngle( eyeAng.pitch ) * 0.05f;
					float velDot = Vector3.Dot( _meleeVelAdd, er.Right );
					bobAng.roll = -bx * 2f - velDot * 5f + MathF.Cos( Time.Now * 5f ) * walk * 2f - ad.yaw * 2f;
					bobAng.yaw = -by * 2f + ad.yaw * 4f;
					bobAng.pitch = ad.pitch * 4f + MathF.Cos( Time.Now * 2f );
				}
				// Exact weapon_melee.lua:499-505: ONLY animate SuicideCutVec after LMB triggers cut (not on pose entry!)
				float sDur = MathF.Max( _rigExact.SuicideTime, 0.1f );
				if ( _rigExact.SuicideCutVec != Vector3.Zero && _meleeSuicideCutStart > 0f && Time.Now < _meleeSuicideCutStart + sDur )
				{
					float cutT = EaseOutElastic( Math.Clamp( (Time.Now - _meleeSuicideCutStart) / sDur, 0f, 1f ) );
					bobPos += _rigExact.SuicideCutVec * cutT;
					bobAng += _rigExact.SuicideCutAng * cutT;
				}
				(pos, ang) = ZMath.LocalToWorld( hp + _meleeAddPosLerp + bobPos + _meleeImpactPos, _rigExact.HoldAng + _meleeAddAngLerp + bobAng + _meleeImpactAng, eyePos + _meleeVelAdd, eyeAng );
				// Exact weapon_hg_extinguisher.lua:117-125 ModelAnimAdd spray-mode transition
				if ( def.Id == "weapon_hg_extinguisher" )
				{
					_extinguisherLerpMode = ZMath.LerpFT( 0.1f, _extinguisherLerpMode, (item?.ModeFlag ?? 0) != 0 ? 1f : 0f, dt );
					if ( _extinguisherLerpMode > 0.001f )
					{
						var ar = ang.ToRotation();
						pos += (ar.Up * -14f + ar.Forward * -5f + ar.Right * 3f) * _extinguisherLerpMode;
						ar = Rotation.FromAxis( ar.Right, 10f * _extinguisherLerpMode )
							* Rotation.FromAxis( ar.Up, 3f * _extinguisherLerpMode )
							* Rotation.FromAxis( ar.Forward, -5f * _extinguisherLerpMode )
							* ar;
						ang = ar.Angles();
					}
				}
			}
			else
			{
				// Exact weapon_tpik_base.lua:156-175: clamp ang.pitch AFTER LocalToWorld(sprintPos, sprintAng)
				bool sprint = ply.IsSprintingInput && !faked && !IsBlocking;
				_tpikSprintAnim = ZMath.Qerp( 0.02f * (dt * 66f), _tpikSprintAnim, sprint ? 1f : 0f );
				pos = eyePos + er.Forward * (hp.x - 4f) + er.Right * hp.y + er.Up * hp.z;
				(_, ang) = ZMath.LocalToWorld( Vector3.Zero, _rigExact.HoldAng, Vector3.Zero, eyeAng );
				if ( _tpikSprintAnim > 0.001f )
				{
					var sp = def.Id == "weapon_ducttape" ? new Vector3( -5f, 0f, -5f ) : Vector3.Zero;
					var sa = _rigExact.SprintAng == Angles.Zero ? new Angles( 20f, 0f, 0f ) : _rigExact.SprintAng;
					(pos, ang) = ZMath.LocalToWorld( sp * _tpikSprintAnim, sa * _tpikSprintAnim, pos, ang );
				}
				if ( def.Category == ZWeaponCategory.Consumable )
				{
					float lim = string.Equals( _rigExact.Base, "weapon_tpik1_base", StringComparison.OrdinalIgnoreCase ) ? 25f : 50f;
					ang.pitch = Math.Clamp( ZMath.NormalizeAngle( ang.pitch ), -lim, lim );
				}
			}

			if ( !string.Equals( _lastPlayedAnimKey, "deploy", StringComparison.OrdinalIgnoreCase )
				&& !string.Equals( _lastPlayedAnimKey, "draw", StringComparison.OrdinalIgnoreCase ) )
			{
				float rAge = Time.Now - _deployStartTime;
				if ( rAge >= 0f && rAge < 0.36f )
				{
					float kRaise = 1f - EaseInOutQuad( Math.Clamp( rAge / 0.36f, 0f, 1f ) );
					var ra = ang.ToRotation();
					pos += (ra.Forward * -4f + ra.Right * -3f + ra.Up * -10f) * kRaise;
					ang += new Angles( 32f * kRaise, -18f * kRaise, -15f * kRaise );
				}
			}

			_desiredPos = _baseGunPos = pos;
			_desiredAng = _baseGunAng = ang;
			_hasDesiredTransform = true;
			_wepModelGo.Enabled = true;
			_wepModelGo.WorldPosition = pos;
			_wepModelGo.WorldRotation = ang.ToRotation();
			_wepModelGo.WorldScale = sc;
			_wepRenderer.RenderType = ModelRenderer.ShadowRenderType.On;

			liveBones = EvaluateWeaponAnim( ply, def, item, new Transform( pos, ang.ToRotation(), sc ) );
		}
		else if ( !def.IsFirearm
			&& ((_curExact is not null && (_curExact.OffsetVec != Vector3.Zero || _curExact.OffsetAng != Angles.Zero))
				|| def.Id is "weapon_painkillers_tpik" or "weapon_breachcharge" or "weapon_matches" or "weapon_grapplinghook") )
		{
			// Exact bone-attached Medicine, Consumables, Walkie-Talkie & Tools (weapon_bandage_sh.lua / weapon_walkie_talkie.lua / breachcharge / matches / hook)
			UpdateHandAttachedItemTransform( ply, ret, def, item, isLocal, faked, dt );
			setRhIk = false;
			setLhIk = false;
		}
		else
		{
			// Legacy / vertex-bounds fallback (tools/medicine/unmounted models without exact rig)
			UpdateLegacyWeaponTransform( ply, def, item, inv, isLocal, faked, dt, out liveBones, out setLhIk );
		}

		if ( ret.IsValid() ) ret.DesiredWeaponPos = _desiredPos;

		// Push live animated TPIK hands & fingers into ZValveBipedRetarget (standing) OR ZFakeRagdoll (faked)!
		if ( !faked && ret.IsValid() && ply.HasGModBody && (setRhIk || setLhIk) )
		{
			PushTpikToRetarget( ply, ret, def, inv, liveBones, setRhIk, setLhIk, pistol, dt );

			// Melee off-hand wall brace when !setLhIk (weapon_melee.lua:644-660) — palm flat against wall (+tr.Normal & facing guard, #454 #5)
			bool isMeleeWeapon = def.Category == ZWeaponCategory.Melee || string.Equals( _rigExact?.Base, "weapon_melee", StringComparison.OrdinalIgnoreCase );
			if ( isMeleeWeapon && !ret.LeftIkEnabled && !(ply.Organism?.LArmAmputated ?? false)
				&& ret.TryGetValveBoneWorld( "ValveBiped.Bip01_Spine4", out var sp4 ) )
			{
				var er = eyeAng.ToRotation();
				var start = sp4.Position - er.Right * 5f;
				var tr = Scene.Trace.Ray( start, start + er.Forward * 30f ).IgnoreGameObjectHierarchy( ply.GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "localweapon", "weapon" ).Run();
				if ( tr.Hit && Vector3.Dot( er.Forward, -tr.Normal ) > 0.35f )
				{
					var upAxis = MathF.Abs( tr.Normal.z ) > 0.95f ? Vector3.Forward : Vector3.Up;
					var palmRot = Rotation.LookAt( tr.Normal, upAxis ) * new Angles( -135f, -90f, 0f ).ToRotation();
					ret.LeftIkEnabled = true;
					ret.LeftHandWorld = new Transform( tr.HitPosition + tr.Normal * 2.2f, palmRot );
				}
			}
		}
		else if ( faked && ply.Fake.IsValid() )
		{
			bool fakeUseNow = IsFakeWeaponInUse( ply );
			bool wantFakeRh = setRhIk && (fakeUseNow || (def.IsFirearm && _lerpedPositioning > 0.06f));
			bool wantFakeLh = setLhIk && fakeUseNow && !(ply.Fake.IsGrabbingLeft && !IsReloading);
			if ( wantFakeRh || wantFakeLh )
			{
				ComputeTpikTargets( ply, def, inv, liveBones, wantFakeRh, wantFakeLh, pistol, dt,
					out bool rEn, out var rTx, out bool lEn, out var lTx,
					out var fingerSrc, out var fingerBones, out string holdL, out string holdR, out bool curlR, out bool curlL );
				ply.Fake.SetVisualTpikTargets( rEn, rTx, lEn, lTx, fingerSrc, fingerBones, holdL, holdR, curlR, curlL );
				if ( ZConVars.RagdollCombat && ret.IsValid() && ply.HasGModBody )
				{
					if ( rEn ) { ret.RightIkEnabled = true; ret.RightHandWorld = rTx; }
					if ( lEn ) { ret.LeftIkEnabled = true; ret.LeftHandWorld = lTx; }
					if ( fingerSrc is not null ) ret.WeaponFingerSource = fingerSrc;
					if ( fingerBones is not null ) ret.WeaponLiveWorldBones = fingerBones;
					if ( !string.IsNullOrEmpty( holdR ) ) ret.HoldPoseR = holdR;
					if ( !string.IsNullOrEmpty( holdL ) ) ret.HoldPoseL = holdL;
					ret.CurlGripR = curlR;
					ret.CurlGripL = curlL;
				}
			}
			else
			{
				ply.Fake.SetVisualTpikTargets( false, global::Transform.Zero, false, global::Transform.Zero );
			}
		}

		// Pinned carryent2 left-hand TPIK persists across weapon switches!
		if ( !faked && HasPinnedCarry )
			ApplyCarryDragTpik( ply, ret, isHands: false );

		// Left-arm ZManip interaction/gesture overlay (cl_zmanip.lua)
		if ( !faked )
			ApplyZManipOverlay( ply, ret, isLocal );

		// Tactical laser beam & flashlight
		UpdateLaserAndFlashlight( ply, def, inv );
	}

	private bool TryGetLegacyReloadProgress( out float part )
	{
		if ( IsReloading )
		{
			float dur = MathF.Max( ReloadDuration, 0.1f );
			part = Math.Clamp( 1.15f - (GetReloadRemaining() - 0.05f) / dur, 0f, 1f );
			return true;
		}
		if ( !_usingExactFake && IsShotgunReloadActive )
		{
			// Legacy shell-reload per-shell keyframe progress (weapon_m4super, weapon_winchester, weapon_sks; #454 #3; clock-skew-safe)
			float until = Networking.IsHost ? ShootgunReloadUntil : _localShotgunReloadUntil;
			if ( until > _lastLegacyShellUntil + 0.15f || _legacyShellStart <= 0f )
			{
				_legacyShellStart = Time.Now;
				_legacyShellDur = Math.Clamp( until - Time.Now, 0.35f, 1.5f );
				_lastLegacyShellUntil = until;
			}
			part = Math.Clamp( (Time.Now - _legacyShellStart) / MathF.Max( _legacyShellDur, 0.1f ), 0f, 1f );
			return true;
		}
		_legacyShellStart = 0f;
		_lastLegacyShellUntil = 0f;
		part = 0f;
		return false;
	}

	private void PushTpikToRetarget( ZPlayer ply, ZValveBipedRetarget ret, ZWeaponDef def, ZInventory inv, Transform[] liveBones, bool setRh, bool setLh, bool pistol, float dt )
	{
		ComputeTpikTargets( ply, def, inv, liveBones, setRh, setLh, pistol, dt,
			out bool rEn, out var rTx, out bool lEn, out var lTx,
			out var fingerSrc, out var fingerBones, out string holdL, out string holdR, out bool curlR, out bool curlL );
		if ( rEn ) { ret.RightIkEnabled = true; ret.RightHandWorld = rTx; }
		if ( lEn ) { ret.LeftIkEnabled = true; ret.LeftHandWorld = lTx; }
		if ( fingerSrc is not null ) ret.WeaponFingerSource = fingerSrc;
		if ( fingerBones is not null ) ret.WeaponLiveWorldBones = fingerBones;
		if ( !string.IsNullOrEmpty( holdR ) ) ret.HoldPoseR = holdR;
		if ( !string.IsNullOrEmpty( holdL ) ) ret.HoldPoseL = holdL;
		ret.CurlGripR = curlR;
		ret.CurlGripL = curlL;
	}

	private void ComputeTpikTargets( ZPlayer ply, ZWeaponDef def, ZInventory inv, Transform[] liveBones, bool setRh, bool setLh, bool pistol, float dt,
		out bool rEn, out Transform rTx, out bool lEn, out Transform lTx,
		out SkinnedModelRenderer fingerSrc, out Transform[] fingerBones,
		out string holdPoseL, out string holdPoseR, out bool curlR, out bool curlL )
	{
		rEn = false; lEn = false;
		rTx = global::Transform.Zero; lTx = global::Transform.Zero;
		fingerSrc = null; fingerBones = null;
		holdPoseL = ""; holdPoseR = "";
		curlR = false; curlL = false;

		bool canL = setLh && !(ply.Organism?.LArmAmputated ?? false) && !(ply.FlashlightOn && !IsReloading && !def.TwoHanded);
		bool canR = setRh && !(ply.Organism?.RArmAmputated ?? false);
		var wm = _wepRenderer.Model;

		bool hasLiveRh = false, hasLiveLh = false;
		Transform rhTx = global::Transform.Zero, lhTx = global::Transform.Zero;
		if ( liveBones is not null && wm is not null )
		{
			hasLiveRh = TryFindNormalizedBone( wm, liveBones, "ValveBiped.Bip01_R_Hand", out rhTx );
			hasLiveLh = TryFindNormalizedBone( wm, liveBones, "ValveBiped.Bip01_L_Hand", out lhTx );
		}

		if ( (_usingExactFake || _usingExactReal) && (hasLiveRh || hasLiveLh) )
		{
			if ( canR && hasLiveRh ) { rEn = true; rTx = rhTx.WithScale( 1f ); }
			if ( canL && hasLiveLh ) { lEn = true; lTx = lhTx.WithScale( 1f ); }
			fingerSrc = _wepRenderer;
			fingerBones = liveBones;
		}
		else if ( _usingExactWorld && _rigExact is not null )
		{
			// Exact homigrad_base non-fake WorldModel TPIK (shared.lua:2226-2273)
			var vec1 = _handPos - _handAng.ToRotation().Up * 1f;
			var ang1 = _handAng;
			var lhBaseAng = (ang1.ToRotation() * Rotation.FromAxis( Vector3.Forward, -90f )).Angles();
			var (vec2, ang2) = ZMath.LocalToWorld( _rigExact.LHPos, _rigExact.LHAng, vec1, lhBaseAng );

			if ( TryGetLegacyReloadProgress( out float part ) )
			{
				var rOff = SampleKeyVec( _rigExact.ReloadAnimRH, part, ReloadWasEmpty, out _ );
				var rAngOff = SampleKeyAng( _rigExact.ReloadAnimRHAng, part );
				var lOff = SampleKeyVec( _rigExact.ReloadAnimLH, part, ReloadWasEmpty, out string lhMarker );
				var lAngOff = SampleKeyAng( _rigExact.ReloadAnimLHAng, part );
				ApplyProceduralMagMarker( def.Id, lhMarker );
				(vec1, ang1) = ZMath.LocalToWorld( rOff, rAngOff, vec1, ang1 );
				(vec2, ang2) = ZMath.LocalToWorld( lOff, lAngOff, vec2, ang2 );
			}

			string holdPose = def.Id == "weapon_draco" ? "ak_hold" : (pistol ? "pistol_hold2" : "ak_hold");
			if ( canR )
			{
				rEn = true;
				rTx = new Transform( vec1, ang1.ToRotation() );
				holdPoseR = holdPose;
			}
			if ( canL )
			{
				lEn = true;
				lTx = new Transform( vec2, ang2.ToRotation() );
				holdPoseL = holdPose;
			}
		}
		else if ( _hasAuthoredGrip )
		{
			var wtx = _wepModelGo.WorldTransform;
			if ( canR ) { rEn = true; rTx = wtx.ToWorld( _wepRhBind ).WithScale( 1f ); }
			if ( canL ) { lEn = true; lTx = wtx.ToWorld( _wepLhBind ).WithScale( 1f ); }
			fingerSrc = _wepRenderer;
		}
		else
		{
			// Legacy bounds grip for unmounted firearms and non-TPIK items (medicine, tools, explosives)
			var wtx = new Transform( _baseGunPos, _baseGunAng.ToRotation() );
			float len = MathF.Max( _gunMaxs.x - _gunMins.x, 4f );
			float h = MathF.Max( _railZ - _gunMins.z, 2f );
			Vector3 rOff = Vector3.Zero, lOff = Vector3.Zero;
			Angles rAngOff = Angles.Zero, lAngOff = Angles.Zero;
			if ( _rigExact is not null && TryGetLegacyReloadProgress( out float part ) )
			{
				rOff = SampleKeyVec( _rigExact.ReloadAnimRH, part, ReloadWasEmpty, out _ );
				rAngOff = SampleKeyAng( _rigExact.ReloadAnimRHAng, part );
				lOff = SampleKeyVec( _rigExact.ReloadAnimLH, part, ReloadWasEmpty, out string lhMarker );
				lAngOff = SampleKeyAng( _rigExact.ReloadAnimLHAng, part );
				ApplyProceduralMagMarker( def.Id, lhMarker );
			}
			if ( def.IsFirearm )
			{
				if ( canR )
				{
					float rx = pistol ? 0.16f : 0.28f;
					var rg = new Vector3( _gunMins.x + len * rx, _gunCenter.y - 0.5f, _gunMins.z + h * 0.48f ) + rOff;
					var ra = (pistol ? new Angles( -4f, -22f, 166f ) : new Angles( -3f, 2f, 168f )) + rAngOff;
					rEn = true;
					rTx = new Transform( wtx.PointToWorld( rg ), wtx.Rotation * ra.ToRotation() );
					holdPoseR = pistol ? "pistol_hold2" : "ak_hold";
				}
				if ( canL )
				{
					var lg = pistol
						? new Vector3( _gunMins.x + len * 0.22f, _gunCenter.y + 0.75f, _gunMins.z + h * 0.38f ) + lOff
						: new Vector3( _gunMins.x + len * 0.65f, _gunCenter.y + 0.55f, _handguardBottomZ ) + lOff;
					var la = (pistol ? new Angles( -8f, -4f, -8f ) : new Angles( 6f, -19f, -40f )) + lAngOff;
					lEn = true;
					lTx = new Transform( wtx.PointToWorld( lg ), wtx.Rotation * la.ToRotation() );
					holdPoseL = pistol ? "pistol_hold2" : "ak_hold";
				}
			}
			else
			{
				// Non-firearm legacy items (medicine, tools, explosives, non-zanim melee): hold in hand instead of floating
				if ( canR )
				{
					var rg = _gunCenter + new Vector3( -len * 0.12f, -0.4f, -h * 0.1f );
					rEn = true;
					rTx = new Transform( wtx.PointToWorld( rg ), wtx.Rotation * new Angles( -10f, 15f, 160f ).ToRotation() );
					curlR = true;
				}
				if ( def.TwoHanded && canL )
				{
					var lg = _gunCenter + new Vector3( len * 0.16f, 0.5f, -h * 0.08f );
					lEn = true;
					lTx = new Transform( wtx.PointToWorld( lg ), wtx.Rotation * new Angles( -6f, -15f, -25f ).ToRotation() );
					curlL = true;
				}
			}
		}

		// Foregrip LHandPos/LHandAng & HandHold override + grip_akdong bodygroups (shared.lua:2333-2361, sh_weaponatts.lua:1113-1167)
		string gripId = inv?.ActiveGripId ?? "";
		string gripBgSig = $"{def.Id}|{gripId}";
		if ( gripBgSig != _appliedGripBgSig && _wepRenderer.IsValid() && _wepRenderer.Model is not null )
		{
			_appliedGripBgSig = gripBgSig;
			if ( !_isSubstitutedModel )
			{
				if ( gripId == "grip_akdong" && def.Id is "weapon_ak74" or "weapon_rpk" )
					ZGModContent.ApplyBodyGroups( _wepRenderer, def.Id == "weapon_ak74" ? "02900080302" : "02300051022" );
				else if ( def.Id is "weapon_ak74" or "weapon_rpk" && !string.IsNullOrEmpty( _rigExact?.FakeBodyGroups ) )
					ZGModContent.ApplyBodyGroups( _wepRenderer, _rigExact.FakeBodyGroups );
			}
		}

		if ( canL && !string.IsNullOrEmpty( gripId ) && _attGripGo.IsValid() && _attGripGo.Enabled && ZAttachmentExactData.TryGet( gripId, out var gEx ) && !gEx.ShouldtUseLHand )
		{
			bool onGrip = (!IsReloading || GetReloadRemaining() < 1f) && !IsSuiciding;
			if ( gEx.LHandPos != Vector3.Zero )
			{
				_gripHandLerp = ZMath.LerpFT( 0.1f, _gripHandLerp, onGrip ? 0f : 1f, dt );
				var gripTx = _attGripGo.WorldTransform.WithScale( 1f ).ToWorld( new Transform( gEx.LHandPos, gEx.LHandAng.ToRotation() ) ).WithScale( 1f );
				lEn = true;
				lTx = lTx.Scale.x > 0.01f
					? global::Transform.Lerp( gripTx, lTx, _gripHandLerp, true )
					: gripTx;
				if ( onGrip )
					holdPoseL = !string.IsNullOrEmpty( gEx.HandHold ) ? gEx.HandHold : "grip_hold";
			}
			else if ( onGrip && !string.IsNullOrEmpty( gEx.HandHold ) )
			{
				// e.g. grip1_ak740 has LHandPos == Zero + HandHold = "grip_hold"
				holdPoseL = gEx.HandHold;
				_gripHandLerp = 1f;
			}
			else _gripHandLerp = 1f;
		}
		else _gripHandLerp = 1f;
	}

	/// <summary>Exact per-weapon melee CustomBlockAnim poses (weapon_melee.lua:1634 + 8 subclasses).</summary>
	private static void ApplyMeleeCustomBlockAnim( string weaponId, string curSeq, ref Vector3 addP, ref Angles addA )
	{
		switch ( weaponId )
		{
			case "weapon_melee":
				addP += new Vector3( 2f, -18f, 5f );
				addA += new Angles( 0f, 60f, 20f );
				break;
			case "weapon_buck200knife":
			case "weapon_sogknife":
				addP += new Vector3( 15f, -7f, -4f );
				addA += new Angles( -60f, 90f, 60f );
				break;
			case "weapon_pocketknife":
				if ( !string.Equals( curSeq, "cut", StringComparison.OrdinalIgnoreCase ) )
				{
					addP += new Vector3( 0f, 3f, 2f );
					addA += new Angles( 0f, 8f, -15f );
				}
				else
				{
					addP += new Vector3( -4f, 8f, -2f );
					addA.roll -= 30f;
				}
				break;
			case "weapon_hg_sledgehammer":
				addP += new Vector3( 2f, -5f, -2f );
				addA += new Angles( 15f, 0f, 45f );
				break;
			case "weapon_ram":
				addP += new Vector3( -4f, 2f, 5f );
				addA += new Angles( 0f, 0f, -30f );
				break;
			case "weapon_hg_spear":
			case "weapon_hg_spear_knife":
			case "weapon_hg_spear_pro":
				addP += new Vector3( -5f, -2.5f, 4.5f );
				addA += new Angles( -8f, 6f, -10f );
				break;
			case "weapon_tomahawk":
			case "weapon_hatchet":
				addP += new Vector3( -4f, -3.0f, 5.0f );
				addA += new Angles( -26f, -5f, -12f );
				break;
			case "weapon_brick":
			case "weapon_hg_bottle":
			case "weapon_hg_mug":
			case "weapon_hg_glassshard":
			case "weapon_hg_glassshard_taped":
				addP += new Vector3( -3f, -2.0f, 4.5f );
				addA += new Angles( -20f, -4f, -8f );
				break;
			case "weapon_hg_extinguisher":
				addP += new Vector3( 0f, -5f, -5f );
				addA += new Angles( 0f, 30f, -60f );
				break;
			default:
				addP += new Vector3( -4f, 8f, -2f );
				addA.roll -= 30f;
				break;
		}
	}

	/// <summary>
	/// Exact bone-attached Medicine, Consumables, Walkie-Talkie &amp; Tools (weapon_bandage_sh.lua, weapon_adrenaline.lua,
	/// weapon_bigconsumable.lua, weapon_walkie_talkie.lua) with OffsetVec/OffsetAng &amp; SWEP:Animation() arm bone layers.
	/// </summary>
	private void UpdateHandAttachedItemTransform( ZPlayer ply, ZValveBipedRetarget ret, ZWeaponDef def, ZWeaponItem item, bool isLocal, bool faked, float dt )
	{
		bool isWalkie = def.Id == "weapon_walkie_talkie";
		bool handcuffed = ply.Organism?.Handcuffed ?? false;
		bool useLeft = isWalkie || (ply.Organism?.RArmAmputated ?? false);
		string boneName = useLeft ? "ValveBiped.Bip01_L_Hand" : "ValveBiped.Bip01_R_Hand";

		// Drive SWEP:Animation() arm bone layers on standing body (skip while Handcuffed so Retarget waist-pin owns both arms)
		// Medicine, consumables, and matches drive their own pose without twisting _medHoldAnim.
		bool animateHold = def.Category is not (ZWeaponCategory.Medicine or ZWeaponCategory.Consumable) && def.Id != "weapon_matches";
		bool holdingInput = animateHold && (ply.NetInputAttack1 || ply.NetInputAttack2);
		_medHoldAnim = animateHold ? ZMath.LerpFT( 0.1f, _medHoldAnim, holdingInput ? 100f : 0f, dt ) : 0f;
		float hold = _medHoldAnim;
		if ( !faked && !handcuffed && ret.IsValid() && ply.HasGModBody )
		{
			float aimZ = (isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles).ToRotation().Forward.z;
			bool ducking = ply.IsCrouching;
			if ( isWalkie )
			{
				bool onGround = ply.IsLocalHuman ? (ply.Controller?.IsOnGround ?? true) : ply.SyncedOnGround;
				bool still = onGround && ply.GetVelocity().LengthSquared <= 1000f && !ducking;
				bool radioOn = ply.PlayerData?.RadioEnabled ?? true;
				bool activeTx = ply.NetInputAttack1 && radioOn;
				if ( still )
				{
					ret.SetBoneLayer( "l_upperarm", Vector3.Zero, radioOn ? new Angles( -15f, -10f, 10f ) : Angles.Zero, "walkietalkie", 0.01f, dt );
					ret.SetBoneLayer( "l_forearm", Vector3.Zero, radioOn ? new Angles( 5f, -65f, -60f ) : Angles.Zero, "walkietalkie", 0.01f, dt );
					ret.SetBoneLayer( "r_upperarm", Vector3.Zero, activeTx ? new Angles( 0f, -40f, -18f ) : Angles.Zero, "walkietalkie", 0.01f, dt );
					ret.SetBoneLayer( "r_forearm", Vector3.Zero, activeTx ? new Angles( -5f, -5f, -70f ) : Angles.Zero, "walkietalkie", 0.01f, dt );
				}
			}
			else if ( def.Id == "weapon_handcuffs_key" )
			{
				// Exact weapon_handcuffs_key.lua:92-99
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, -10f - hold / 1.5f, 10f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, hold, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -10f, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, 10f, 0f ), "bandage", 0.01f, dt );
			}
			else if ( def.Id == "weapon_hg_jam" )
			{
				// Exact weapon_hg_jam.lua:120-124
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 20f, -hold * 0.5f - 20f, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, hold, 0f ), "bandage", 0.01f, dt );
			}
			else if ( def.Id == "weapon_breachcharge" )
			{
				// Exact weapon_breachcharge.lua:47-50
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( hold / 6f, -hold / 1.2f, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, hold * 0.5f, 0f ), "bandage", 0.01f, dt );
			}
			else if ( def.Id == "weapon_matches" )
			{
				bool striking = Time.Now < _matchStrikeUntil;
				float strikeEnv = striking ? MathF.Sin( Math.Clamp( 1f - (_matchStrikeUntil - Time.Now) / 0.36f, 0f, 1f ) * MathF.PI ) : 0f;
				bool lit = IsMatchLit;
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 8f - strikeEnv * 10f, -26f - strikeEnv * 12f, 6f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -18f - strikeEnv * 16f, 12f ), "bandage", 0.01f, dt );
				if ( lit || striking )
				{
					ret.SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 14f - strikeEnv * 8f, -38f - strikeEnv * 10f + (lit ? -8f : 0f), -12f ), "bandage", 0.01f, dt );
					ret.SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -34f - strikeEnv * 12f, -10f ), "bandage", 0.01f, dt );
				}
				else
				{
					ret.SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 4f, -14f, -4f ), "bandage", 0.01f, dt );
					ret.SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -12f, 0f ), "bandage", 0.01f, dt );
				}
			}
			else if ( def.Id == "weapon_hg_shuriken" )
			{
				// Exact weapon_hg_shuriken.lua:121-130 (1P raised ready pose; 3P uses grenade holdtype)
				if ( isLocal )
					ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( -90f, 0f, -60f ), "bandage", 0.01f, dt );
			}
			else if ( def.Id is "weapon_adrenaline" or "weapon_morphine" or "weapon_fentanyl" or "weapon_naloxone" or "weapon_mannitol" or "weapon_needle" or "weapon_fury13" or "weapon_fury16" )
			{
				// Clamp syringe hold <= 50 so forearm yaw never twists -200 deg backwards through elbow (#444 #6)
				float syrHold = Math.Clamp( hold, 0f, 50f );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( -syrHold / 6f, -syrHold * 2f, -15f ), "bandage", 0.01f, dt );
			}
			else if ( def.Id == "weapon_medkit_sh" )
			{
				// Exact weapon_medkit_sh.lua:75-79
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 30f - hold / 5f, -30f + hold * 0.5f + 20f * aimZ * (ducking ? -3f : -1f), 5f - hold / 4f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( hold / 25f, -hold / 2.5f, 35f - hold / 1.4f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -10f, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, 10f, 0f ), "bandage", 0.01f, dt );
			}
			else if ( def.Id is "weapon_painkillers" or "weapon_painkillers_tpik" or "weapon_betablock" or "weapon_thiamine" )
			{
				// Exact weapon_painkillers.lua:71-75
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 30f + 10f * aimZ, (-50f - hold) + 10f * aimZ * (ducking ? -4f : -2f) + hold * 0.5f, 10f - hold / 3f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( -10f, -hold, -hold ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -10f, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, 10f, 0f ), "bandage", 0.01f, dt );
			}
			else if ( def.Category == ZWeaponCategory.Consumable )
			{
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, -10f - hold, 10f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( -15f, -hold, -hold ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -10f, 0f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, 10f, 0f ), "bandage", 0.01f, dt );
			}
			else if ( def.Category == ZWeaponCategory.Medicine )
			{
				ret.SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 30f - hold / 4f, -30f + hold / 2f + 20f * aimZ, 5f - hold / 3.5f ), "bandage", 0.01f, dt );
				ret.SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( hold / 10f, -hold / 2.5f, 35f - hold / 1.5f ), "bandage", 0.01f, dt );
			}

			// Flush updated arm bone layers BEFORE querying palm world transform (zero 1-frame palm lag, #429 #2 / #466!)
			ret.FlushDirtyBoneLayers( dt );
		}

		// When handcuffed while standing, read the solved waist-pinned R_Hand from GModBodyRenderer (UpdateWeaponTransform runs before FinalizeIkAndPush!)
		Transform hTx = global::Transform.Zero;
		bool hasBone = (handcuffed && !faked && ply.HasGModBody && ply.GModBodyRenderer.IsValid()
				&& ZBoneUtil.TryGetBoneTransform( ply.GModBodyRenderer, boneName, out hTx ))
			|| ply.TryGetBoneWorld( boneName, out hTx, out _ );

		if ( def.Id == "weapon_grapplinghook" && _activeGrappleHook.IsValid() )
		{
			_wepModelGo.Enabled = false;
			_hasDesiredTransform = false;
		_hasAnalyticalPose = false;
		_lastWeaponTransformAt = -10f;
			return;
		}
		if ( hasBone )
		{
			bool hasExactOff = _curExact is not null && (_curExact.OffsetVec != Vector3.Zero || _curExact.OffsetAng != Angles.Zero);
			var offVec = hasExactOff ? _curExact.OffsetVec : def.Id switch
			{
				"weapon_painkillers_tpik" => new Vector3( 2.5f, -2.5f, 0f ),
				"weapon_breachcharge" => new Vector3( 2f, 7.5f, 0f ),
				"weapon_matches" => new Vector3( 3.0f, -1.8f, -0.4f ),
				"weapon_grapplinghook" => new Vector3( 4f, 1f, 0f ),
				_ => Vector3.Zero
			};
			var offAng = hasExactOff ? _curExact.OffsetAng : def.Id switch
			{
				"weapon_painkillers_tpik" => new Angles( -30f, 20f, 180f ),
				"weapon_breachcharge" => new Angles( 60f, -40f, 90f ),
				"weapon_matches" => new Angles( 0f, 90f, 90f ),
				"weapon_grapplinghook" => new Angles( 0f, 0f, 180f ),
				_ => Angles.Zero
			};
			if ( def.Id == "weapon_breachcharge" )
			{
				// Exact weapon_breachcharge.lua:51-53 placement tilt as LMB is held
				float hf = hold * 0.01f;
				offVec.x += hf * 4f;
				offAng.pitch += hf * 75f;
				offAng.roll -= hf * 110f;
			}
			float sc = _curExact?.ModelScale > 0.05f ? _curExact.ModelScale : def.Id switch
			{
				"weapon_breachcharge" => 0.42f,
				"weapon_matches" => 1.5f,
				"weapon_grapplinghook" => 0.8f,
				_ => 1f
			};
			if ( def.Id == "weapon_bandage_sh" && item is not null )
			{
				// Exact weapon_bandage_sh.lua:144 dynamic bandage shrink by MedPool (max 40)
				float pool = item.MedPool > 0f ? item.MedPool : 40f;
				sc = Math.Clamp( pool / (40f * 0.8f), 0.5f, 1f );
			}
			else if ( def.Id == "weapon_bigbandage_sh" && item is not null )
			{
				// Exact weapon_bigbandage_sh.lua:47 dynamic big bandage shrink by MedPool (max 150)
				float pool = item.MedPool > 0f ? item.MedPool : 150f;
				sc = Math.Clamp( (pool / (150f * 0.8f)) * 1.1f, 0.5f, 1.1f );
			}
			float hAge = Time.Now - _deployStartTime;
			if ( hAge >= 0f && hAge < 0.32f )
			{
				float hk = 1f - EaseInOutQuad( Math.Clamp( hAge / 0.32f, 0f, 1f ) );
				offVec += new Vector3( -3.5f, -2.5f, -5.0f ) * hk;
				offAng += new Angles( 28f, -22f, -10f ) * hk;
				sc *= MathX.Lerp( 1f, 0.78f, hk );
			}
			var (wPos, wAng) = ZMath.LocalToWorld( offVec, offAng, hTx.Position, hTx.Rotation.Angles() );
			_desiredPos = _baseGunPos = wPos;
			_desiredAng = _baseGunAng = wAng;
			_hasDesiredTransform = true;
			_wepModelGo.Enabled = true;
			_wepModelGo.WorldPosition = wPos;
			_wepModelGo.WorldRotation = wAng.ToRotation();
			_wepModelGo.WorldScale = sc;
			_wepRenderer.RenderType = ModelRenderer.ShadowRenderType.On;
			if ( _anim.Bank is not null )
				EvaluateWeaponAnim( ply, def, item, new Transform( wPos, wAng.ToRotation(), sc ) );
		}
		else if ( handcuffed && def.Id == "weapon_handcuffs_key" )
		{
			_wepModelGo.Enabled = false;
			_hasDesiredTransform = false;
		_hasAnalyticalPose = false;
		_lastWeaponTransformAt = -10f;
		}
		else
		{
			UpdateLegacyWeaponTransform( ply, def, item, ply.Inventory, isLocal, faked, dt, out _, out _ );
		}

		UpdateHeldLitMatchVisual( ply, def, isLocal, faked );
	}

	private void DestroyHeldMatchVisual()
	{
		if ( _heldMatchGo.IsValid() ) _heldMatchGo.Destroy();
		_heldMatchGo = null;
		_heldMatchFlameGo = null;
		_heldMatchLight = null;
	}

	private void UpdateHeldLitMatchVisual( ZPlayer ply, ZWeaponDef def, bool isLocal, bool faked )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( def?.Id != "weapon_matches" || !IsMatchLit || !ply.IsValid() || !Scene.IsValid() )
		{
			DestroyHeldMatchVisual();
			return;
		}

		bool useLeft = !(ply.Organism?.LArmAmputated ?? false);
		string matchHandBone = useLeft ? "ValveBiped.Bip01_L_Hand" : "ValveBiped.Bip01_R_Hand";
		if ( !ply.TryGetBoneWorld( matchHandBone, out var mHandTx, out _ ) )
		{
			if ( _heldMatchGo.IsValid() ) _heldMatchGo.Enabled = false;
			return;
		}

		if ( !_heldMatchGo.IsValid() )
		{
			_heldMatchGo = new GameObject( true, "HeldMatch" ) { NetworkMode = NetworkMode.Never };
			_heldMatchGo.Tags.Add( "weapon" );
			if ( isLocal ) _heldMatchGo.Tags.Add( "localweapon" );

			var visGo = new GameObject( true, "HeldMatchMesh" ) { Parent = _heldMatchGo, NetworkMode = NetworkMode.Never };
			visGo.Tags.Add( "weapon" );
			if ( isLocal ) visGo.Tags.Add( "localweapon" );
			var mr = visGo.AddComponent<ModelRenderer>();
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;

			const float sc = 0.42f;
			void ApplyMatchModel( Model m )
			{
				if ( !visGo.IsValid() || !mr.IsValid() || m is null ) return;
				mr.Model = m;
				visGo.LocalScale = sc;
				visGo.LocalRotation = Rotation.Identity;
				visGo.LocalPosition = -(m.Bounds.Center * sc);
				ZGModContent.FixMissingMaterials( mr, false, isWeapon: false );
			}

			string mp = ZGModContent.ResolvePath( "mount://gmod/models/weapons/gleb/matchhead.mdl.vmdl" );
			bool asyncDone = false;
			var mdl = ZGModContent.GetModelOrFallback( mp, ZModels.Box, loaded =>
			{
				asyncDone = true;
				ApplyMatchModel( loaded );
			}, out bool ok );
			if ( !asyncDone && mdl is not null )
			{
				if ( ok ) ApplyMatchModel( mdl );
				else
				{
					mr.Model = mdl;
					visGo.LocalScale = 0.04f;
					mr.Tint = new Color( 0.72f, 0.56f, 0.36f );
				}
			}

			_heldMatchFlameGo = ZBloodSystem.SpawnMatchFlameVfx( Scene, _heldMatchGo, new Vector3( 0f, 0f, 2.35f ), enableLight: true, lightRadius: 210f );
			_heldMatchLight = _heldMatchFlameGo?.GetComponentInChildren<PointLight>();
		}

		_heldMatchGo.Enabled = true;
		var eyeAng = isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
		var palmOff = useLeft ? new Vector3( 3.2f, 1.8f, 0.8f ) : new Vector3( 4.2f, -2.0f, 1.4f );
		_heldMatchGo.WorldPosition = mHandTx.Position + mHandTx.Rotation * palmOff;
		_heldMatchGo.WorldRotation = faked
			? (Rotation.FromYaw( eyeAng.yaw ) * Rotation.FromPitch( 10f ))
			: (Rotation.FromYaw( eyeAng.yaw ) * Rotation.FromPitch( 12f ));

		if ( _heldMatchLight.IsValid() )
		{
			float flick = 1f + MathF.Sin( Time.Now * 23f ) * 0.12f + MathF.Sin( Time.Now * 37f ) * 0.08f;
			_heldMatchLight.LightColor = new Color( 1.0f, 0.58f, 0.18f ) * (1.6f * flick);
			_heldMatchLight.Radius = 210f * (0.94f + 0.06f * flick);
			_heldMatchLight.Shadows = false;
		}
	}

	private static bool TryFindNormalizedBone( Model wm, Transform[] worldBones, string valveName, out Transform tx )
	{
		var b = ZBoneUtil.GetBone( wm, valveName );
		if ( b is not null && b.Index < worldBones.Length && worldBones[b.Index].Scale.x > 0f )
		{
			tx = worldBones[b.Index];
			return true;
		}
		foreach ( var cand in wm.Bones.AllBones )
		{
			if ( cand.Index < worldBones.Length && worldBones[cand.Index].Scale.x > 0f
				&& ZBoneUtil.NameEquals( ZValveBipedRetarget.NormalizeTpikBoneName( cand.Name ), valveName ) )
			{
				tx = worldBones[cand.Index];
				return true;
			}
		}
		tx = global::Transform.Zero;
		return false;
	}

	private void UpdateHandsTpik( ZPlayer ply, ZValveBipedRetarget ret, string weaponId, bool isLocal, float dt )
	{
		// Exact weapon_hands_sh.lua:354: skip 3P fist TPIK on HeadcrabZombie unless carrying (use zombie claw animations)
		if ( !isLocal && ply.PlayerClass == ZPlayerClassId.HeadcrabZombie && !_grabbedBody.IsValid() && !SyncedCarryActive )
			return;

		if ( !FistsRaised )
		{
			_wasFistsRaised = false;
			_meleeVelAdd = Vector3.Zero;
			_meleeVelAddVel = Vector3.Zero;
			_meleeWalkLerp = 0f;
			_fistsBlockingAnim = 0f;
			_fistsBlockingR = Vector3.Zero;
			_fistsBlockingL = Vector3.Zero;
			_coolBlockAngR = Angles.Zero;
			_coolBlockAngL = Angles.Zero;
			_fistsPauseUntil = 0f;
			_fistsLastEvalTime = 0f;
			_fistsImpactPos = Vector3.Zero;
			_fistsImpactAng = Angles.Zero;
			return;
		}
		bool coolHands = weaponId == "weapon_hg_coolhands" && ply.PlayerClass != ZPlayerClassId.Furry && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie;
		if ( !_wasFistsRaised )
		{
			_wasFistsRaised = true;
			_fistsAnimSeq = coolHands ? "Draw" : "fists_draw";
			_fistsAnimStart = Time.Now;
			_fistsAnimDur = 1.0f; // exact weapon_hands_sh.lua:1323
		}
		if ( !ret.IsValid() || !ply.HasGModBody ) return;

		var eyeAng = isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
		if ( ply.PlayerClass == ZPlayerClassId.HeadcrabZombie )
			eyeAng.pitch = Math.Clamp( ZMath.NormalizeAngle( eyeAng.pitch ), -60f, 60f );
		var eyePos = ply.GetHgEyePos( eyeAng );
		bool claw = ply.PlayerClass is ZPlayerClassId.Furry or ZPlayerClassId.HeadcrabZombie;
		int wantKind = claw ? 1 : (coolHands ? 2 : 0);
		if ( _fistsBankCached is null || _fistsBankKind != wantKind )
		{
			_fistsBankKind = wantKind;
			_fistsBankCached = wantKind switch
			{
				1 => ZAnimBank.GetForModel( "models/weapons/salat/anims/furry_fists.mdl" ) ?? ZAnimBank.GetForModel( "models/weapons/c_arms_animations.mdl" ),
				2 => ZAnimBank.GetForModel( "models/z_city/nmrih/weapons/fists/v_me_fists.mdl" ) ?? ZAnimBank.GetForModel( "models/weapons/c_arms_animations.mdl" ),
				_ => ZAnimBank.GetForModel( "models/weapons/c_arms_animations.mdl" ) ?? ZAnimBank.GetForModel( "models/weapons/salat/anims/furry_fists.mdl" )
			};
		}

		// Exact weapon_hands_sh.lua:107 & coolhands/cl_init.lua:181 smooth qerp blocking transition
		_fistsBlockingAnim = ZMath.Qerp( 0.05f * (dt * 66f), _fistsBlockingAnim, IsBlocking ? 1f : 0f );

		// Exact weapon_hands_sh.lua:143-224 inertia & walk bob
		var vel = ply.GetVelocity();
		bool onGround = ply.IsLocalHuman ? (ply.Controller?.IsOnGround ?? true) : ply.SyncedOnGround;
		float velLenLerp = _meleeVelAdd.Length;
		_meleeWalkLerp = ZMath.LerpFT( 0.1f, _meleeWalkLerp, velLenLerp * 200f, dt );
		float walk = Math.Clamp( _meleeWalkLerp / 200f, 0f, 1f );
		_meleeWalkTime += walk * dt * (onGround ? 1f : 0f);
		_meleeVelAddVel = ZMath.LerpVectorFT( 0.9f, _meleeVelAddVel * 0.99f, -vel * 0.01f, dt );
		_meleeVelAdd = ZMath.LerpVectorFT( 0.03f, _meleeVelAdd, _meleeVelAddVel, dt );

		Vector3 addPos = Vector3.Zero;
		Angles addAng = Angles.Zero;
		if ( isLocal )
		{
			float huy = _meleeWalkTime;
			float bx = (MathF.Cos( huy ) * MathF.Sin( huy ) * walk + MathF.Cos( Time.Now * 5f ) * walk * MathF.Sin( Time.Now * 2f ) * 0.5f) * 0.5f;
			float by = (MathF.Sin( huy ) * walk + MathF.Sin( Time.Now * 5f ) * walk * MathF.Cos( Time.Now * 4f ) * 0.5f) * 0.5f;
			var ad = ply.AngleDiff;
			addPos.z = bx * 2f * velLenLerp * 0.3f - velLenLerp + ad.pitch * 2f;
			addPos.y = by * 2f * velLenLerp * 0.3f - ad.yaw * 2f;
			addPos.x = ZMath.NormalizeAngle( eyeAng.pitch ) * 0.05f;
			float velDot = Vector3.Dot( _meleeVelAdd, eyeAng.ToRotation().Right );
			addAng.roll = -bx * 2f - velDot * 5f + MathF.Cos( Time.Now * 5f ) * walk * 2f;
			addAng.yaw = -by * 2f + ad.yaw * 4f;
			addAng.pitch = ad.pitch * 4f + MathF.Cos( Time.Now * 2f );
		}

		// Exact weapon_hands_sh.lua:143-153,221-226 & coolhands/cl_init.lua:218-228,296-299:
		// ModelAnim overwrites DrawWorldModel's initial pos/ang with fresh hg.eye + EyeAngles and applies ONLY HoldPos + vechuy(-12,0,0)
		// (normal: (-12,0,0), coolhands: (7,0,2)+(-12,0,0)=(-5,0,2), zombie: (5,-2,-7)+(-12,0,0)=(-7,-2,-7), +10 fwd for claws).
		var eyeRot = eyeAng.ToRotation();
		var hpos = claw && ply.PlayerClass == ZPlayerClassId.HeadcrabZombie
			? new Vector3( -7f, -2f, -7f )
			: (coolHands ? new Vector3( -5f, 0f, 2f ) : new Vector3( -12f, 0f, 0f ));
		var hang = coolHands ? new Angles( 1f, 0f, 0f ) : Angles.Zero;
		if ( Time.Now >= _fistsPauseUntil )
		{
			_fistsImpactPos = ZMath.LerpVectorFT( 0.16f, _fistsImpactPos, Vector3.Zero, dt );
			_fistsImpactAng = ZMath.LerpAngleFT( 0.16f, _fistsImpactAng, Angles.Zero, dt );
		}
		var (rootPos, rootAng) = ZMath.LocalToWorld( hpos + addPos + _fistsImpactPos, hang + addAng + _fistsImpactAng, eyePos + _meleeVelAdd, eyeAng );
		if ( claw )
			rootPos += rootAng.ToRotation().Forward * 10f;

		if ( _fistsBankCached is not null
			&& (_fistsBankCached.BoneByName.TryGetValue( "ValveBiped.Bip01_L_Hand", out int lIdx ) || _fistsBankCached.BoneByName.TryGetValue( "ValveBiped_Bip01_L_Hand", out lIdx ))
			&& (_fistsBankCached.BoneByName.TryGetValue( "ValveBiped.Bip01_R_Hand", out int rIdx ) || _fistsBankCached.BoneByName.TryGetValue( "ValveBiped_Bip01_R_Hand", out rIdx )) )
		{
			int nb = _fistsBankCached.Bones.Length;
			if ( _fistsLocalPos.Length != nb )
			{
				_fistsLocalPos = new Vector3[nb];
				_fistsLocalRot = new Rotation[nb];
				_fistsModelPos = new Vector3[nb];
				_fistsModelRot = new Rotation[nb];
			}
			_fistsBankCached.ResetBuffersToBind( _fistsLocalPos, _fistsLocalRot );
			if ( Time.Now < _fistsPauseUntil )
			{
				// Shift start time forward while fist hitstop-paused so punches visibly bite into targets without teleporting on resume
				if ( _fistsLastEvalTime > 0f )
					_fistsAnimStart += Math.Clamp( Time.Now - _fistsLastEvalTime, 0f, 0.1f );
			}
			_fistsLastEvalTime = Time.Now;
			float elapsed = Time.Now - _fistsAnimStart;
			ZAnimBank.Sequence seq = null;
			float cycle = 0f;
			bool inAction = !string.IsNullOrEmpty( _fistsAnimSeq ) && elapsed >= 0f && elapsed < _fistsAnimDur;
			if ( inAction )
			{
				string mappedSeq = coolHands ? (_fistsAnimSeq.ToLowerInvariant() switch
				{
					"fists_draw" => "Draw",
					"fists_left" => "Attack_Quick_1",
					"fists_right" => "Attack_Quick_2",
					"fists_uppercut" => "Attack_Charge_End",
					"fists_shove" or "shove" => "Shove",
					_ => _fistsAnimSeq
				}) : _fistsAnimSeq;
				seq = _fistsBankCached.FindSequence( mappedSeq ) ?? _fistsBankCached.FindSequence( _fistsAnimSeq );
				cycle = Math.Clamp( elapsed / MathF.Max( _fistsAnimDur, 0.01f ), 0f, 1f );
			}
			bool isIdleAnim = seq is null;
			if ( isIdleAnim )
			{
				seq = coolHands
					? (_fistsBankCached.FindSequence( "Idle" ) ?? _fistsBankCached.FindFirstMatching( "idle" ))
					: (_fistsBankCached.FindSequence( "fists_idle_01" ) ?? _fistsBankCached.FindFirstMatching( "idle" ));
				float dur = seq is not null && seq.Duration > 0.1f ? MathF.Min( seq.Duration, 12f ) : 4f;
				cycle = (Time.Now % dur) / dur;
			}
			if ( seq is not null )
				_fistsBankCached.SampleSequenceInto( seq, cycle, _fistsLocalPos, _fistsLocalRot, 1f );

			for ( int i = 0; i < nb; i++ )
			{
				int p = _fistsBankCached.Bones[i].Parent;
				if ( p >= 0 && p < i )
				{
					_fistsModelPos[i] = _fistsModelPos[p] + _fistsModelRot[p] * _fistsLocalPos[i];
					_fistsModelRot[i] = _fistsModelRot[p] * _fistsLocalRot[i];
				}
				else
				{
					_fistsModelPos[i] = _fistsLocalPos[i];
					_fistsModelRot[i] = _fistsLocalRot[i];
				}
			}

			// Exact weapon_hands_sh.lua:345-349,416-491 & coolhands/cl_init.lua:342-348,416-491 hand offsets + wrist rotation
			Vector3 posAddWorld = isLocal ? (eyeRot * addPos) : Vector3.Zero;
			Vector3 targetBlkR, targetBlkL;
			if ( coolHands )
			{
				targetBlkR = IsBlocking ? new Vector3( -1f, 1f, 2f ) : (isIdleAnim ? new Vector3( -1f, 1f, 1f ) : Vector3.Zero);
				targetBlkL = IsBlocking ? new Vector3( -2f, -3.5f, 6f ) : (isIdleAnim ? new Vector3( -4f, -2f, 0.5f ) : Vector3.Zero);
			}
			else
			{
				bool isZombie = ply.PlayerClass == ZPlayerClassId.HeadcrabZombie;
				targetBlkR = IsBlocking ? new Vector3( -2f, 3f, -2f ) : (isZombie ? new Vector3( 0f, -1f, 2f ) : Vector3.Zero);
				targetBlkL = IsBlocking ? new Vector3( -2f, -3f, 4f ) : (isZombie ? new Vector3( 0f, 1f, 0.5f ) : Vector3.Zero);
			}
			_fistsBlockingR = ZMath.LerpVectorFT( 0.1f, _fistsBlockingR, targetBlkR, dt );
			_fistsBlockingL = ZMath.LerpVectorFT( 0.1f, _fistsBlockingL, targetBlkL, dt );

			var rootRot = rootAng.ToRotation();
			Vector3 rPos = rootPos + rootRot * _fistsModelPos[rIdx] + posAddWorld * -0.2f - eyeRot.Right * 2f + eyeRot * _fistsBlockingR;
			Vector3 lPos = rootPos + rootRot * _fistsModelPos[lIdx] + posAddWorld * -0.7f + eyeRot.Right * 2f + eyeRot * _fistsBlockingL;
			Rotation rRot = rootRot * _fistsModelRot[rIdx];
			Rotation lRot = rootRot * _fistsModelRot[lIdx];

			if ( coolHands )
			{
				var blkAng = new Angles( 80f, 0f, 70f );
				var idlAng = new Angles( 60f, 0f, 50f );
				var targetAngR = IsBlocking ? blkAng : (isIdleAnim ? idlAng : Angles.Zero);
				var targetAngL = IsBlocking ? blkAng * -1f : (isIdleAnim ? idlAng * -1f : Angles.Zero);
				_coolBlockAngR = ZMath.LerpAngleFT( 0.1f, _coolBlockAngR, targetAngR, dt );
				_coolBlockAngL = ZMath.LerpAngleFT( 0.1f, _coolBlockAngL, targetAngL, dt );
				rRot = rRot * _coolBlockAngR.ToRotation();
				lRot = lRot * _coolBlockAngL.ToRotation();
			}

			ret.RightIkEnabled = !(ply.Organism?.RArmAmputated ?? false);
			ret.LeftIkEnabled = !(ply.Organism?.LArmAmputated ?? false);
			ret.RightHandWorld = new Transform( rPos, rRot );
			ret.LeftHandWorld = new Transform( lPos, lRot );
			// Live animated fist/claw fingers directly from ZAnimBank (c_arms_animations / furry_fists / v_me_fists)
			ret.SetFingerBankPose( _fistsBankCached, _fistsModelPos, _fistsModelRot );
			ret.CurlGripR = ret.CurlGripL = false;
			_swingAnim = _swingAnim.LerpTo( 0f, dt * 10f );
			return;
		}

		var eye = new Transform( eyePos, eyeRot );
		float punchPush = _swingAnim * 12f;
		bool leftPunch = string.Equals( _fistsAnimSeq, "fists_left", StringComparison.OrdinalIgnoreCase );
		var sway = isLocal ? new Vector3( 0f, -ply.AngleDiff.yaw * 0.25f, -ply.AngleDiff.pitch * 0.2f ) : Vector3.Zero;
		float blk = _fistsBlockingAnim;
		var rLocal = new Vector3( 13f + (leftPunch ? 0f : punchPush) - blk * 2f, -4.8f + blk * 3f, -5.5f - blk * 2f ) + sway;
		var lLocal = new Vector3( 14.5f + (leftPunch ? punchPush : 0f) - blk * 2f, 4.8f - blk * 3f, -4.8f + blk * 4f ) + sway;
		ret.RightIkEnabled = !(ply.Organism?.RArmAmputated ?? false);
		ret.LeftIkEnabled = !(ply.Organism?.LArmAmputated ?? false);
		ret.RightHandWorld = new Transform( eye.PointToWorld( rLocal ), eye.Rotation * new Angles( -35f, 35f, 165f ).ToRotation() );
		ret.LeftHandWorld = new Transform( eye.PointToWorld( lLocal ), eye.Rotation * new Angles( -35f, -35f, -15f ).ToRotation() );
		ret.CurlGripR = ret.CurlGripL = !claw;
		_swingAnim = _swingAnim.LerpTo( 0f, dt * 10f );
	}

	/// <summary>Exact brass knuckles 3D model on R_Hand (weapon_hands_sh.lua:337-341, 494-510).</summary>
	private void UpdateBrassKnuckles( ZPlayer ply, ZValveBipedRetarget ret, ZInventory inv, bool inHands )
	{
		if ( Application.IsDedicatedServer ) return;
		bool show = inHands && (inv?.HasBrassKnuckles ?? false) && !(ply.Organism?.RArmAmputated ?? false)
			&& !_grabbedBody.IsValid() && !SyncedCarryActive;
		if ( !show )
		{
			if ( _knuckleGo.IsValid() ) _knuckleGo.Enabled = false;
			return;
		}
		if ( !_knuckleGo.IsValid() || !_knuckleMr.IsValid() )
		{
			string kPath = ZGModContent.ResolvePath( "mount://gmod/models/mosi/fallout4/props/weapons/melee/knuckles.mdl.vmdl" );
			if ( string.IsNullOrEmpty( kPath ) ) return;
			_knuckleGo = new GameObject( true, "ZBrassKnuckles" ) { Parent = ply.GameObject, NetworkMode = NetworkMode.Never };
			_knuckleGo.Tags.Add( "weapon" );
			if ( ply.IsLocalHuman ) _knuckleGo.Tags.Add( "localweapon" );
			_knuckleMr = _knuckleGo.AddComponent<ModelRenderer>();
			_knuckleMr.RenderType = ModelRenderer.ShadowRenderType.On;
			var km = ZGModContent.GetModelOrFallback( kPath, null, l =>
			{
				if ( _knuckleMr.IsValid() ) { _knuckleMr.Model = l; ZGModContent.FixMissingMaterials( _knuckleMr, false, isWeapon: true ); }
			}, out bool ok );
			if ( ok && km is not null ) { _knuckleMr.Model = km; ZGModContent.FixMissingMaterials( _knuckleMr, false, isWeapon: true ); }
			_knuckleGo.WorldScale = 0.9f;
		}
		if ( !_knuckleGo.IsValid() || !_knuckleMr.IsValid() || _knuckleMr.Model is null ) return;

		Transform rhTx;
		if ( ret.IsValid() && ret.RightIkEnabled && ret.RightHandWorld.Scale.x > 0.01f )
			rhTx = ret.RightHandWorld;
		else if ( !ply.TryGetBoneWorld( "ValveBiped.Bip01_R_Hand", out rhTx, out _ ) )
		{
			_knuckleGo.Enabled = false;
			return;
		}
		var offPos = FistsRaised ? new Vector3( 2.2f, -0.5f, 0f ) : new Vector3( 4.5f, -2f, -0.2f );
		var offAng = FistsRaised ? new Angles( 0f, 90f, 90f ) : new Angles( 0f, 0f, -80f );
		var (wp, wa) = ZMath.LocalToWorld( offPos, offAng, rhTx.Position, rhTx.Rotation.Angles() );
		_knuckleGo.WorldPosition = wp;
		_knuckleGo.WorldRotation = wa.ToRotation();
		_knuckleGo.WorldScale = 0.9f;
		_knuckleGo.Enabled = true;
	}

	private void ApplyCarryDragTpik( ZPlayer ply, ZValveBipedRetarget ret, bool isHands )
	{
		bool hasHostBody = _grabbedBody.IsValid();
		if ( (!hasHostBody && !SyncedCarryActive) || !ret.IsValid() || !ply.HasGModBody ) return;
		ret.SetFingerBankPose( null, null, null );
		bool twoHands = isHands && (hasHostBody ? _grabbedBody.Mass > 15f : SyncedCarryTwoHands);
		var wantedPos = hasHostBody ? _grabbedBody.WorldTransform.PointToWorld( _grabLocalOffset ) : SyncedCarryWorldPos;
		var target = wantedPos;
		Transform sp4 = global::Transform.Zero;
		bool hasSp4 = ret.TryGetValveBoneWorld( "ValveBiped.Bip01_Spine4", out sp4 );
		if ( hasSp4 )
		{
			var start = sp4.Position;
			var d = wantedPos - start;
			float len = MathF.Min( d.Length, 40f );
			var dir = d.Length > 0.001f ? (d / d.Length) : Vector3.Forward;
			// Exact cl_tpik.lua:1465-1473: wall clamp so arms don't clip through walls
			var tr = Scene.Trace.Ray( start, start + dir * len )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "localweapon", "weapon" ).Run();
			target = tr.Hit ? (tr.HitPosition - tr.Normal * 4f) : (start + dir * len);

			// Exact DragHands torso twist (cl_tpik.lua:1480-1486)
			if ( isHands )
			{
				var eyeA = ply.IsLocalHuman ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
				float dot = Vector3.Dot( (target - start).Normal, eyeA.ToRotation().Right );
				ret.SetBoneLayer( "spine", Vector3.Zero, new Angles( 0f, 0f, -dot * 20f ), "holding" );
				ret.SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 0f, -dot * 25f ), "holding2" );
				ret.SetBoneLayer( "head", Vector3.Zero, new Angles( 0f, 0f, dot * 30f ), "holding3" );
			}
		}

		// Exact cl_tpik.lua:1495-1525 posMul wrist pitch/roll & LArmAmputated RH fallback
		bool lAmp = ply.Organism?.LArmAmputated ?? false;
		bool rAmp = ply.Organism?.RArmAmputated ?? false;
		float posDot = hasSp4 ? Vector3.Dot( (target - sp4.Position).Normal, sp4.Rotation.Forward ) * -50f : 0f;
		float posMul = Math.Clamp( posDot / 20f, 0.1f, 1.5f );
		float posMul2 = Math.Clamp( -posDot / 20f, -1f, 1f );
		float posMul3 = Math.Clamp( (-posDot + 30f) / 20f, 1f, 2f );
		var angL = new Angles( -30f * posMul, 5f, -70f * posMul2 );
		var angR = new Angles( -30f * posMul, -5f, 120f * posMul3 );

		var normVec = wantedPos - ply.GetEyeTransform().Position;
		var normAng = normVec.LengthSquared > 0.0001f ? normVec.Normal.EulerAngles : ply.SyncedEyeAngles;
		var look = normAng.ToRotation();

		if ( !lAmp )
		{
			var (lp, la) = ZMath.LocalToWorld( new Vector3( 0f, twoHands ? 3f : 0f, 0f ), angL, target, normAng );
			ret.LeftIkEnabled = true;
			ret.LeftHandWorld = new Transform( lp, la.ToRotation() );
			ret.CurlGripL = true;
		}
		if ( (twoHands || lAmp) && !rAmp )
		{
			var (rp, ra) = ZMath.LocalToWorld( new Vector3( 0f, twoHands ? -3f : 0f, 0f ), angR, target, normAng );
			ret.RightIkEnabled = true;
			ret.RightHandWorld = new Transform( rp, ra.ToRotation() );
			ret.CurlGripR = true;
		}
	}

	private static Rotation GetFallbackModelRotCorrection( Model mdl )
	{
		if ( mdl is null ) return Rotation.Identity;
		var att = mdl.GetAttachment( "muzzle" );
		if ( !att.HasValue ) return Rotation.Identity;
		var corr = Rotation.Identity;
		if ( att.Value.Rotation.Forward.x < -0.5f )
			corr = Rotation.FromYaw( 180f ) * corr;
		if ( (corr * att.Value.Rotation.Up).z < -0.5f )
			corr = Rotation.FromRoll( 180f ) * corr;
		return corr;
	}

	private void UpdateLegacyWeaponTransform( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, ZInventory inv, bool isLocal, bool faked, float dt, out Transform[] liveBones, out bool setLh )
	{
		liveBones = null;
		bool sprinting = ply.IsSprintingInput && !faked && _adsBlend < 0.2f;
		_sprintBlend = _sprintBlend.LerpTo( sprinting ? 1f : 0f, dt * 9f );
		_suicideBlend = _suicideBlend.LerpTo( IsSuiciding ? 1f : 0f, dt * 7f );
		_recoilKickBack = _recoilKickBack.LerpTo( 0f, dt * 13f );
		_recoilKickPitch = _recoilKickPitch.LerpTo( 0f, dt * 11f );

		var anchor = new Transform( _aimAnchorPos, _aimAnchorAng.ToRotation() );
		float targetTuck = 0f;
		if ( isLocal && def.IsFirearm )
		{
			float gunLen = def.TwoHanded ? 34f : 18f;
			var trReq = Scene.Trace.Ray( anchor.Position, anchor.Position + anchor.Rotation.Forward * gunLen )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "localweapon", "weapon" );
			if ( ply.Fake?.RagdollObject.IsValid() == true )
				trReq = trReq.IgnoreGameObjectHierarchy( ply.Fake.RagdollObject );
			var tr = trReq.Run();
			if ( tr.Hit ) targetTuck = Math.Clamp( 1f - tr.Fraction, 0f, 0.7f );
		}
		_wallTuck = _wallTuck.LerpTo( targetTuck, dt * (targetTuck > _wallTuck ? 24f : 8f) );
		_lerpCloseAnim = _wallTuck;

		bool small = def.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;
		float meshLen = MathF.Max( _gunMaxs.x - _gunMins.x, 4f );
		Rotation rotOff = _usingMountedModel ? GetModelRotOffset() : GetFallbackModelRotCorrection( _wepRenderer.Model );
		Vector3 hipPos, adsPos;
		if ( _usingMountedModel )
		{
			if ( def.IsFirearm )
			{
				var opticAtt = ZGModCatalog.GetAttachment( inv?.ActiveOpticId );
				float sightRaise = opticAtt is not null ? (opticAtt.MountType == "dovetail" ? 1.85f : 2.0f) : (small ? 1.15f : 0.45f);
				float gripModelX = _gunMins.x + meshLen * (small ? 0.18f : 0.30f);
				hipPos = new Vector3( (small ? 13.5f : 10f) - gripModelX, (small ? -3.4f : -3.9f) - _gunCenter.y, -(_railZ + (small ? 3.2f : 3.7f)) );
				adsPos = new Vector3( (small ? 12f : 9.2f) - gripModelX, -_gunCenter.y, -(_railZ + sightRaise - 0.15f) );
			}
			else if ( def.Category == ZWeaponCategory.Medicine )
				hipPos = adsPos = new Vector3( 16.8f - _gunCenter.x, -5.8f - _gunCenter.y, -(_gunCenter.z + 7.4f) );
			else if ( def.Category == ZWeaponCategory.Grenade )
				hipPos = adsPos = new Vector3( 13.8f - _gunCenter.x, -4.6f - _gunCenter.y, -(_gunCenter.z + 3.8f) );
			else if ( def.Category == ZWeaponCategory.Melee )
				hipPos = adsPos = def.TwoHanded
					? new Vector3( 19.5f - _gunCenter.x, -7.8f - _gunCenter.y, -(_gunCenter.z + 9.2f) )
					: new Vector3( 15.2f - _gunCenter.x, -5.8f - _gunCenter.y, -(_gunCenter.z + 3.0f) );
			else
				hipPos = adsPos = new Vector3( 14.5f - _gunCenter.x, -5.0f - _gunCenter.y, -(_gunCenter.z + 4.4f) );
		}
		else if ( _wepRenderer.Model is { } fbMdl && def.IsFirearm )
		{
			// Fit built-in s&box fallback worldmodels (w_m700, w_spaghellim4, w_m4a1, etc.) from actual rotated bounds
			// so high-pivot or upside-down fallback meshes sit cleanly at hip/ADS level instead of overhead.
			var b = fbMdl.Bounds;
			float sc = MathF.Max( _wepModelGo.WorldScale.x, 0.1f );
			var mins = new Vector3( float.MaxValue );
			var maxs = new Vector3( float.MinValue );
			for ( int i = 0; i < 8; i++ )
			{
				var c = new Vector3( (i & 1) != 0 ? b.Maxs.x : b.Mins.x, (i & 2) != 0 ? b.Maxs.y : b.Mins.y, (i & 4) != 0 ? b.Maxs.z : b.Mins.z );
				var rc = rotOff * (c * sc);
				mins = Vector3.Min( mins, rc );
				maxs = Vector3.Max( maxs, rc );
			}
			float fbLen = MathF.Max( maxs.x - mins.x, 4f );
			float fbMidY = (mins.y + maxs.y) * 0.5f;
			float fbRailZ = maxs.z;
			float gripX = mins.x + fbLen * (small ? 0.18f : 0.30f);
			hipPos = new Vector3( (small ? 13.5f : 11.5f) - gripX, (small ? -3.8f : -4.2f) - fbMidY, -(fbRailZ + (small ? 3.2f : 4.2f)) );
			adsPos = new Vector3( (small ? 12.0f : 9.8f) - gripX, -fbMidY, -(fbRailZ + (small ? 0.9f : 0.45f)) );
		}
		else
		{
			hipPos = small ? new Vector3( 15.5f, -5.2f, -9.2f ) : new Vector3( 14.5f, -5.2f, -11.2f );
			adsPos = small ? new Vector3( 13.5f, 0f, -5.55f ) : new Vector3( 10.8f, 0f, -8.6f );
		}

		var posOff = Vector3.Lerp( hipPos, adsPos, _adsBlend );
		posOff.x -= _recoilKickBack + _wallTuck * 9f;
		posOff.z -= _sprintBlend * 3.8f + (IsReloading ? 4.2f : 0f);
		if ( _swingAnim > 0.01f ) { posOff.x += _swingAnim * 8f; posOff.y += _swingAnim * 5f; }
		if ( IsBlocking ) { posOff.y += 6f; posOff.z += 3f; posOff.x -= 2f; }

		var punch = isLocal ? ply.GunOnlyPunch : Angles.Zero;
		var angOff = new Angles(
			-_recoilKickPitch + punch.pitch * 0.65f + _sprintBlend * 18f + (IsReloading ? 26f : 0f) - _wallTuck * 28f - _swingAnim * 35f,
			punch.yaw * 0.65f - _sprintBlend * 22f + (IsReloading ? 18f : 0f) + _swingAnim * 28f,
			punch.roll * 0.4f + _wallTuck * 18f + (IsBlocking ? 55f : 0f) );
		if ( _suicideBlend > 0.01f )
		{
			posOff = Vector3.Lerp( posOff, new Vector3( 12f, -1.2f, -3.2f ), _suicideBlend );
			angOff = Angles.Lerp( angOff, new Angles( -18f, 165f, 15f ), _suicideBlend );
		}

		float lAge = Time.Now - _deployStartTime;
		if ( lAge >= 0f && lAge < 0.42f )
		{
			float lk = 1f - EaseInOutQuad( Math.Clamp( lAge / 0.42f, 0f, 1f ) );
			posOff.z -= lk * 9f;
			posOff.x -= lk * 5f;
			angOff.pitch += lk * 34f;
			angOff.roll -= lk * 24f;
		}

		var aimTx = new Transform( anchor.PointToWorld( posOff ), anchor.Rotation * angOff.ToRotation() );
		_baseGunPos = aimTx.Position;
		_baseGunAng = aimTx.Rotation.Angles();
		_desiredPos = aimTx.Position;
		_desiredAng = (aimTx.Rotation * rotOff).Angles();
		_hasDesiredTransform = true;

		_wepModelGo.Enabled = true;
		_wepModelGo.WorldPosition = aimTx.Position;
		_wepModelGo.WorldRotation = aimTx.Rotation * rotOff;
		_wepRenderer.RenderType = ModelRenderer.ShadowRenderType.On;

		if ( _anim.Bank is not null )
			liveBones = EvaluateWeaponAnim( ply, def, item, _wepModelGo.WorldTransform );
		else if ( !string.IsNullOrEmpty( _curAsset?.HideBone ) )
			ZGModContent.HideBoneTree( _wepRenderer, _curAsset.HideBone );

		AlignAttachments( aimTx, def, scopedOverlay: false );
		setLh = def.TwoHanded || (small && !IsReloading);
	}

	private void AlignAttachmentsExact( ZPlayer ply, ZWeaponDef def, Transform wepWorld )
	{
		var inv = ply.Inventory;
		var rig = _rigExact;
		if ( rig?.AvailableAttachments is not null && TryGetExactMuzzleAttachment( wepWorld, def?.Id, out var muzPos, out var muzAng ) )
		{
			float slideRecoil = _shootAnimVal * rig.SightSlideOffset;
			PlaceExactAtt( _attSightGo, inv?.ActiveOpticId, "sight", rig, muzPos, muzAng, slideRecoil );
			PlaceExactAtt( _attBarrelGo, inv?.ActiveBarrelId, "barrel", rig, muzPos, muzAng, 0f );
			PlaceExactAtt( _attGripGo, inv?.ActiveGripId, "grip", rig, muzPos, muzAng, 0f );
			PlaceExactAtt( _attLaserGo, inv?.ActiveLaserId, "underbarrel", rig, muzPos, muzAng, 0f );
			PlaceExtraAttachmentsExact( rig, muzPos, muzAng );
			return;
		}
		AlignAttachments( wepWorld, def, scopedOverlay: false );
	}

	private bool TryGetExactMuzzleAttachment( Transform wepWorld, string weaponId, out Vector3 pos, out Angles ang )
	{
		var rig = _rigExact;
		if ( _wepRenderer.IsValid() && _wepRenderer.Model is not null && rig is not null )
		{
			string attName = (_usingExactFake && !string.IsNullOrEmpty( rig.FakeAttachment )) ? rig.FakeAttachment : "muzzle";
			// Read attachment in local space and apply current-frame wepWorld to avoid 1-frame world lag during movement/turning
			Transform? localAtt = _wepRenderer.GetAttachment( attName, false )
				?? _wepRenderer.GetAttachment( "muzzle", false )
				?? _wepRenderer.GetAttachment( "muzzle_flash", false )
				?? _wepRenderer.GetAttachment( "1", false )
				?? _wepRenderer.Model.GetAttachment( attName )
				?? _wepRenderer.Model.GetAttachment( "muzzle" )
				?? _wepRenderer.Model.GetAttachment( "muzzle_flash" )
				?? _wepRenderer.Model.GetAttachment( "1" );
			if ( localAtt.HasValue )
			{
				var worldAtt = wepWorld.ToWorld( localAtt.Value );
				var (p, a) = ZMath.LocalToWorld( rig.AttPos, rig.AttAng, worldAtt.Position, worldAtt.Rotation.Angles() );
				if ( string.Equals( weaponId, "weapon_osipr", StringComparison.OrdinalIgnoreCase ) )
					a = (a.ToRotation() * Rotation.FromAxis( Vector3.Forward, 180f )).Angles();
				if ( _usingExactFake )
					(pos, ang) = ZMath.LocalToWorld( rig.AttachmentPos, rig.AttachmentAng, p, a );
				else
				{
					pos = p;
					ang = a;
				}
				return true;
			}

			// Exact sh_bullet.lua:413-429 fallback when model lacks a muzzle attachment
			var fallbackRot = wepWorld.Rotation * Rotation.FromAxis( Vector3.Forward, 90f );
			var (_, angHuy) = ZMath.LocalToWorld( Vector3.Zero, rig.AttAng, Vector3.Zero, fallbackRot.Angles() );
			var ahRot = angHuy.ToRotation();
			var posHuy = wepWorld.Position + ahRot.Up * rig.AttPos.x + ahRot.Right * rig.AttPos.y + ahRot.Forward * rig.AttPos.z;
			if ( _usingExactFake )
				(pos, ang) = ZMath.LocalToWorld( rig.AttachmentPos, rig.AttachmentAng, posHuy, angHuy );
			else
			{
				pos = posHuy;
				ang = angHuy;
			}
			return true;
		}
		pos = _baseGunPos;
		ang = _baseGunAng;
		return false;
	}

	private static void PlaceExactAtt( GameObject go, string attId, string slot, ZWeaponExact rig, Vector3 muzPos, Angles muzAng, float slideRecoil )
	{
		if ( !go.IsValid() ) return;
		var mr = go.GetComponent<ModelRenderer>();
		go.Enabled = !string.IsNullOrEmpty( attId ) && mr.IsValid() && mr.Model is not null;
		if ( !go.Enabled ) return;

		ZAttachmentExactData.TryGet( attId, out var aEx );
		Vector3 vecAdd = aEx?.Offset ?? Vector3.Zero;
		Angles angAdd = aEx?.Angle ?? Angles.Zero;
		if ( rig.AvailableAttachments.TryGetValue( slot, out var spec ) )
		{
			if ( spec.Mount.HasValue ) vecAdd += spec.Mount.Value;
			if ( spec.MountAngle.HasValue ) angAdd += spec.MountAngle.Value;
			string mt = aEx?.MountType ?? "";
			if ( !string.IsNullOrEmpty( mt ) )
			{
				if ( spec.MountByType is not null && spec.MountByType.TryGetValue( mt, out var mv ) ) vecAdd += mv;
				if ( spec.MountAngleByType is not null && spec.MountAngleByType.TryGetValue( mt, out var ma ) ) angAdd += ma;
			}
			if ( spec.ExplicitList is not null )
			{
				foreach ( var it in spec.ExplicitList )
					if ( it.Id.Equals( attId, StringComparison.OrdinalIgnoreCase ) ) { vecAdd += it.Offset; angAdd += it.Angle; break; }
			}
		}
		var (wp, wa) = ZMath.LocalToWorld( vecAdd, angAdd, muzPos, muzAng );
		// Exact holo16 (Trijicon RMR) pistol slide recoil kick (sh_weaponatts.lua)
		if ( slideRecoil > 0.0001f && string.Equals( attId, "holo16", StringComparison.OrdinalIgnoreCase ) )
			wp -= wa.ToRotation().Forward * slideRecoil;
		go.WorldPosition = wp;
		go.WorldRotation = wa.ToRotation();
		go.WorldScale = aEx?.ModelScale > 0.05f ? aEx.ModelScale : 1f;
	}

	private bool TryGetAttachmentCameraOverride( Angles traceAng, out Vector3 pos )
	{
		pos = Vector3.Zero;
		var inv = Player?.Inventory;
		string oId = inv?.ActiveOpticId ?? "";
		GameObject go = _attSightGo;
		ZAttachmentExact ex = null;
		if ( !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out var sEx ) && sEx.OffsetView != Vector3.Zero )
			ex = sEx;
		else if ( !string.IsNullOrEmpty( inv?.ActiveLaserId ) && ZAttachmentExactData.TryGet( inv.ActiveLaserId, out var lEx ) && lEx.OffsetView != Vector3.Zero )
		{ ex = lEx; go = _attLaserGo; }
		if ( ex is null || !go.IsValid() || !go.Enabled ) return false;

		// Exact swizzle: Vector(-sight[3], -sight[1], -sight[2]) (sh_attachment.lua:245)
		var newView = new Vector3( -ex.OffsetView.z, -ex.OffsetView.x, -ex.OffsetView.y );
		var ang = (traceAng.ToRotation() * Rotation.FromAxis( Vector3.Forward, 90f )).Angles();
		(pos, _) = ZMath.LocalToWorld( newView, Angles.Zero, go.WorldPosition, ang );
		if ( _dualUpViewLerp > 0.001f )
			pos += go.WorldRotation.Up * _dualUpViewLerp;
		return true;
	}

	private void DisableLaserVisuals()
	{
		if ( _laserDotGo.IsValid() ) _laserDotGo.Enabled = false;
		if ( _laserBeamGo.IsValid() ) _laserBeamGo.Enabled = false;
		if ( _laserGlareGo.IsValid() ) _laserGlareGo.Enabled = false;
	}

	private void EnsureLaserVisuals()
	{
		if ( !_laserBeamGo.IsValid() || !_laserBeamLine.IsValid() )
		{
			_laserBeamGo = new GameObject( true, "ZLaserBeam" ) { NetworkMode = NetworkMode.Never };
			_laserBeamGo.Tags.Add( "effect" );
			_laserBeamLine = _laserBeamGo.AddComponent<LineRenderer>();
			_laserBeamLine.UseVectorPoints = true;
			_laserBeamLine.Width = 0.07f;
			_laserBeamLine.Additive = true;
			_laserBeamLine.Lighting = false;
			_laserBeamLine.CastShadows = false;
			_laserBeamGo.Enabled = false;
		}
		if ( !_laserDotGo.IsValid() || !_laserDotLine.IsValid() )
		{
			_laserDotGo = new GameObject( true, "ZLaserDot" ) { NetworkMode = NetworkMode.Never };
			_laserDotGo.Tags.Add( "effect" );
			_laserDotLine = _laserDotGo.AddComponent<LineRenderer>();
			_laserDotLine.UseVectorPoints = true;
			_laserDotLine.Width = 1.2f;
			_laserDotLine.Additive = true;
			_laserDotLine.Lighting = false;
			_laserDotLine.CastShadows = false;
			_laserDotGo.Enabled = false;
		}
		if ( !_laserGlareGo.IsValid() || !_laserGlareLine.IsValid() )
		{
			_laserGlareGo = new GameObject( true, "ZLaserGlare" ) { NetworkMode = NetworkMode.Never };
			_laserGlareGo.Tags.Add( "effect" );
			_laserGlareLine = _laserGlareGo.AddComponent<LineRenderer>();
			_laserGlareLine.UseVectorPoints = true;
			_laserGlareLine.Width = 8f;
			_laserGlareLine.Additive = true;
			_laserGlareLine.Lighting = false;
			_laserGlareLine.CastShadows = false;
			_laserGlareGo.Enabled = false;
		}
	}

	private void UpdateLaserAndFlashlight( ZPlayer ply, ZWeaponDef def, ZInventory inv )
	{
		// Note: _opticFlashlight (and disabling legacy _attFlashlight) is single-owned by SyncAttachmentFlashlight in Optics.cs!
		string laserId = inv?.ActiveLaserId ?? "";
		// Exact sh_attachment.lua:478,536: 4-state LaserToggle (bit 0 = laser, bit 1 = flashlight); stays ON during reload
		int laserMode = inv is not null ? (inv.ActiveLaserToggle != 0 ? inv.ActiveLaserToggle : (inv.ActiveLaserOn ? 1 : 0)) : 0;
		bool laserBeamOn = (laserMode & 1) != 0 && !string.IsNullOrEmpty( laserId ) && def.IsFirearm;
		bool flashLightOn = (laserMode & 2) != 0 && !string.IsNullOrEmpty( laserId ) && def.IsFirearm;
		bool anyTacticalOn = laserBeamOn || flashLightOn;
		var laserDef = anyTacticalOn ? ZGModCatalog.GetAttachment( laserId ) : null;
		ZAttachmentExact laserEx = null;
		if ( anyTacticalOn ) ZAttachmentExactData.TryGet( laserId, out laserEx );

		var beamColor = laserEx is not null && laserEx.LaserColor.a > 0.05f
			? laserEx.LaserColor
			: (laserDef?.LaserColor ?? Color.Transparent);

		if ( anyTacticalOn && !Application.IsDedicatedServer )
		{
			GetMuzzleTrace( ply, out var mPos, out var mAng );
			Vector3 start = mPos;
			Vector3 dir = mAng.ToRotation().Forward;
			if ( _attLaserGo.IsValid() && _attLaserGo.Enabled )
			{
				if ( laserEx is not null && (laserEx.OffsetPos != Vector3.Zero || laserEx.OffsetAng != Angles.Zero) )
				{
					var (lp, la) = ZMath.LocalToWorld( laserEx.OffsetPos, laserEx.OffsetAng, _attLaserGo.WorldPosition, _attLaserGo.WorldRotation.Angles() );
					start = lp;
					var lFwd = la.ToRotation().Forward;
					if ( Vector3.Dot( lFwd, dir ) > 0.9f ) dir = lFwd;
				}
				else
				{
					start = _attLaserGo.WorldPosition;
				}
			}

			bool hasBeam = laserBeamOn && beamColor.a > 0.05f;
			if ( hasBeam )
			{
				EnsureLaserVisuals();
				// Exact sh_attachment.lua:539: 10000 HU range + real 3D rendered beam (no DebugOverlay.Line)
				var trReq = Scene.Trace.Ray( start, start + dir * 10000f )
					.IgnoreGameObjectHierarchy( ply.GameObject )
					.WithoutTags( "effect", "trigger", "pickup", "localweapon", "weapon" );
				if ( ply.Fake?.RagdollObject.IsValid() == true )
					trReq = trReq.IgnoreGameObjectHierarchy( ply.Fake.RagdollObject );
				var tr = trReq.Run();

				float beamLen = start.Distance( tr.EndPosition );
				if ( _laserBeamGo.IsValid() && _laserBeamLine.IsValid() && beamLen > 0.5f )
				{
					_laserBeamLine.Width = 0.07f;
					_laserBeamLine.Color = new Color( beamColor.r, beamColor.g, beamColor.b, 0.34f );
					_laserBeamLine.VectorPoints = [ start, tr.EndPosition ];
					_laserBeamGo.Enabled = true;
				}
				else if ( _laserBeamGo.IsValid() )
				{
					_laserBeamGo.Enabled = false;
				}

				// Exact sh_attachment.lua:554-589: laserSize (3f on laserrpg0) + 1.5x local-viewer scaling (additive translucent dot, #447 #14)
				if ( tr.Hit && _laserDotGo.IsValid() && _laserDotLine.IsValid() )
				{
					float laserSize = laserEx?.LaserSize > 0.05f ? laserEx.LaserSize : (laserId == "laserrpg0" ? 3f : 1f);
					float distScale = MathF.Max( beamLen / 300f, 0.2f ) * (ply.IsLocalHuman ? 1.5f : 1f);
					float dotRadius = Math.Clamp( 0.55f * laserSize * distScale, 0.22f, ply.IsLocalHuman ? 4.2f : 2.2f );
					var dotPos = tr.HitPosition + tr.Normal * MathF.Min( dotRadius * 0.25f, 0.4f );
					var dotAxis = Scene.Camera.IsValid() ? Scene.Camera.WorldRotation.Right : Vector3.Cross( tr.Normal, MathF.Abs( tr.Normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
					_laserDotLine.Width = dotRadius * 1.2f;
					_laserDotLine.Color = new Color( beamColor.r, beamColor.g, beamColor.b, 0.92f );
					_laserDotLine.VectorPoints = [ dotPos - dotAxis * (dotRadius * 0.6f), dotPos + dotAxis * (dotRadius * 0.6f) ];
					_laserDotGo.Enabled = true;
				}
				else if ( _laserDotGo.IsValid() )
				{
					_laserDotGo.Enabled = false;
				}
			}
			else
			{
				if ( _laserBeamGo.IsValid() ) _laserBeamGo.Enabled = false;
				if ( _laserDotGo.IsValid() ) _laserDotGo.Enabled = false;
			}

			// Exact sh_attachment.lua:517-530, 595-610: blinding glare when another player aims laser or flashlight at local camera
			bool showGlare = false;
			if ( !ply.IsLocalHuman && Scene.Camera.IsValid() )
			{
				var camPos = Scene.Camera.WorldPosition;
				var camFwd = Scene.Camera.WorldRotation.Forward;
				var toCam = camPos - start;
				float distToCam = toCam.Length;
				bool hasFlash = flashLightOn && (laserEx?.SupportFlashlight ?? (laserDef?.HasFlashlight == true))
					&& (!(laserEx?.NvgFlashlight ?? (laserDef?.IsIrFlashlight == true)) || (ZPlayer.Local?.Armor?.NvgActive == true));
				float facingCam = distToCam > 2f ? Vector3.Dot( dir, toCam / distToCam ) : 0f;
				float viewDot = Vector3.Dot( dir, camFwd );
				float laserDeg = hasBeam && facingCam > 0.96f ? ZMath.InBack( Math.Clamp( -viewDot - 0.355f, 0f, 1f ) ) : 0f;
				float flashDeg = hasFlash && facingCam > 0.7f ? Math.Clamp( (facingCam - 0.7f) / 0.3f, 0f, 1f ) : 0f;
				float glareAmt = MathF.Max( laserDeg, flashDeg );
				if ( glareAmt > 0.05f && distToCam < 2400f )
				{
					var visTr = Scene.Trace.Ray( start + dir * 6f, camPos )
						.IgnoreGameObjectHierarchy( ply.GameObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "localweapon", "weapon" ).Run();
					if ( !visTr.Hit )
					{
						EnsureLaserVisuals();
						if ( _laserGlareGo.IsValid() && _laserGlareLine.IsValid() )
						{
							float distMul = Math.Clamp( distToCam / 200f, 1f, 3f );
							float glareRad = Math.Clamp( (laserDeg >= flashDeg ? 6f : 9f) * glareAmt * distMul, 0.8f, 22f );
							var glarePos = start + dir * 2.5f;
							var camRight = Scene.Camera.WorldRotation.Right;
							_laserGlareLine.Width = glareRad * 1.4f;
							_laserGlareLine.Color = laserDeg >= flashDeg
								? new Color( beamColor.r, beamColor.g, beamColor.b, 0.55f * glareAmt )
								: new Color( 1f, 0.98f, 0.92f, 0.60f * glareAmt );
							_laserGlareLine.VectorPoints = [ glarePos - camRight * (glareRad * 0.7f), glarePos + camRight * (glareRad * 0.7f) ];
							_laserGlareGo.Enabled = true;
							showGlare = true;
						}
					}
				}
			}
			if ( !showGlare && _laserGlareGo.IsValid() ) _laserGlareGo.Enabled = false;
		}
		else
		{
			DisableLaserVisuals();
		}
	}
}

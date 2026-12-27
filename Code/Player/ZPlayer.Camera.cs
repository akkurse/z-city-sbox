namespace ZCity;

public struct ZCameraView
{
	public Vector3 Origin;
	public Angles Angles;
	public Rotation? RotationOverride;
	public float Fov;
	public float ZNear;
	public float ZFar;
	public bool DrawViewer;
}

public sealed partial class ZPlayer
{
	// Global multiplier for all visual screen/post-processing/camera effects (preserves Otrub blackout & NVG)
	public const float VisualEffectStrengthMul = 0.5f;

	// Exact sh_viewpunch.lua constants
	private const float PunchDamping = 5f;
	private const float PunchSpring = 75f; // 5 * 15

	private Angles _eyeAngles;
	private float _localLean;
	private float _leanLerp;
	private bool _wasLeaning;
	private float _lastLeanSend;
	private float _prevLeanForStam;
	private float _currentFov = 75f;
	private float _lerpFovAdd;
	private float _lerpFovAdd2;
	private bool _hgZoomToggle;
	private float _suppression;

	// 4-channel ViewPunch (vp1=cam+gun, vp2=gun-only, vp3=weapon mouse drag, vp4=low-cons sway)
	private Angles _vp1, _vp1Vel, _vp1Last;
	private Angles _vp2, _vp2Vel, _vp2Last;
	private Angles _vp3, _vp3Vel, _vp3Last;
	private Angles _vp4, _vp4Vel, _vp4LastWeighted;

	// CoolCamera & AltLook state (cl_fake.lua + cl_camera.lua)
	private Angles _realAngle;
	private Angles _realAngleLerp;
	private Angles _coolDiff;
	private bool _hasRealAngle;
	private Rotation _fakeCamRot = Rotation.Identity;
	private bool _hasFakeCamRot;
	private Rotation? _floorRollSpine;
	private float _lookX;
	private float _lookY;
	private float _lastLookSend;
	private float _deathLerp;
	private float _thirdPersonAimLerp = 1f;
	private Angles _fakeOldAngles;
	private Rotation _fakeOldRot = Rotation.Identity;
	private Angles _deathLocalAng;
	private Rotation _deathLocalRot = Rotation.Identity;
	private bool _hasDeathLocalAng;
	private float _lastPreRenderErrTime = -10f;
	private readonly Queue<(float X, float Y)> _brainMouseFifo = new();
	private bool _wasFakedCam;
	private float _fakeEnterTime = -10f;
	private bool _wasFakedEquip;
	private bool _wasHideEquip;
	private bool _wasAliveCam = true;
	private float _lastEyeSendTime = -1f;
	private Angles _lastSentEyeAngles;

	// Smooth client-side post-processing lerps (cl_screeneffects.lua:395-419, cl_main.lua:456)
	private float _ppPainLerp;
	private float _ppShockLerp;
	private float _ppO2Lerp;
	private float _ppConsLerp = 1f;
	private float _ppTempLerp = 36.7f;
	private float _ppDisorientLerp;
	private float _ppBloodSatLerp = 1f;
	private float _ppBloodLossLerp;
	private float _ppHypoxLerp;
	private float _ppAdrenLerp;
	private float _ppAssimLerp;
	private float _ppBurnLerp;
	private float _ppPepperLerp;
	private float _ppNauseaLerp;
	private float _ppExhaustLerp;
	private float _exhaustBreathPhase;
	private float _hitFlashLerp;
	private float _prevPainAdd;
	private float _prevShock;
	private float _lastHitSeenTime = -100f;
	private float _otrubFadeLerp;
	private float _berserkWindupStart = -1f;
	private float _berserkActiveStart = -1f;
	private float _berserkDropBurstEnd;
	private float _berserkBurstAccum;
	private bool _wasBerserkActive;
	private float _noradStartTime = -1f;
	private float _noradBurstEnd;
	private float _noradBurstAccum;
	private bool _wasNoradActive;
	private bool _wasNvgActive;
	private float _nvgBlurFade;
	private float _otrubWakeUntil;
	private bool _isCamUnderwater;
	private float _nextWaterProbe;
	private float _waterDiveDarkUntil;
	private float _waterLerp;
	private float _waterBlurLerp;
	private float _lastDistantCrackTime = -10f;
	private Angles _unfakeStartDelta;
	private Rotation _unfakeStartDeltaRot = Rotation.Identity;
	private bool _hasUnfakeDelta;
	private float _duckFraction;
	private float DuckEased => _duckFraction * _duckFraction * (3f - 2f * _duckFraction);

	// hg.cam_things state (cl_camera.lua:588-644)
	private Angles _eyeAnglesOld;
	private Rotation _camOldRot = Rotation.Identity;
	private Angles _torsoOld;
	private bool _hasCamOld;
	public Vector3 AngleDiffLocalVec { get; private set; }
	public Vector3 AngleDiffLocalVec2 { get; private set; }
	public Angles AngleDiff { get; private set; }
	public Angles AngleDiff2 { get; private set; }
	public Vector3 PosDiff { get; private set; }
	public Vector3 PosDiff2 { get; private set; }
	public Vector3 PosDiff23 { get; private set; }
	public Vector3 PosDiff3 { get; private set; }
	public Angles OffsetView { get; set; }

	// HGAddView walk bob state
	private Vector3 _velocityAdd;
	private Vector3 _velocityAddVel;
	private float _walkLerped;
	private float _walkTime;
	public float XMove { get; private set; }

	// Last screen shakes (sh_utility.lua:1823-1867)
	private struct ScreenShakeItem
	{
		public Vector3 Pos;
		public float Amplitude;
		public float Frequency;
		public float Duration;
		public float Radius;
		public bool AirShake;
		public float Created;
		public float NextRoll;
		public Vector3 Normal;
		public Vector3 Final;
	}
	private readonly List<ScreenShakeItem> _screenShakes = new();

	// Flashbang blind level & breath/pulse think
	public float FlashBlind { get; set; }
	public float FlashWhitePeak => _flashPeakWhite;
	private float _flashPeakWhite;
	private float _prevFlashBlind;
	public float PulseThink => _breathPhase;
	private bool _breathSfxFired;
	private float _lastViewpunchTickTime = -1f;

	public Angles LocalEyeAngles => _eyeAngles;
	public Rotation LocalEyeRotation => (Fake?.IsFaked == true && _hasFakeCamRot) ? _fakeCamRot : _eyeAngles.ToRotation();
	public Angles ViewPunch1 => _vp1;
	public Angles ViewPunch2 => _vp2;
	public Angles ViewPunch3 => _vp3;
	public Angles ViewPunch4 => _vp4 * (1f - CalculateConsciousnessMul());
	public Angles GunOnlyPunch => _vp2 + _vp3;
	public Angles AllViewPunch => _vp2 + _vp3 + ViewPunch4;
	public Angles LookLag => AngleDiff;
	public float Suppression => _suppression;
	public float LocalLean => _localLean;
	public float LookX => _lookX;
	public float LookY => _lookY;
	public bool IsZoomToggled => _hgZoomToggle;
	public float ThirdPersonAimLerp => _thirdPersonAimLerp;

	public void ToggleZoom() => _hgZoomToggle = !_hgZoomToggle;

	private static bool IsFiniteAngles( Angles a )
		=> float.IsFinite( a.pitch ) && float.IsFinite( a.yaw ) && float.IsFinite( a.roll );

	public void SetLocalEyeAngles( Angles ang )
	{
		if ( !IsFiniteAngles( ang ) ) return;
		_eyeAngles = ang;
		_fakeCamRot = ang.ToRotation().Normal;
		_hasFakeCamRot = Fake?.IsFaked == true;
		_realAngle = ang;
		_realAngleLerp = ang;
		_coolDiff = Angles.Zero;
		_hasRealAngle = true;
		_eyeAnglesOld = ang.WithRoll( 0f );
		_camOldRot = _fakeCamRot;
		_hasCamOld = false;
		AngleDiffLocalVec = Vector3.Zero;
		AngleDiffLocalVec2 = Vector3.Zero;
		AngleDiff = Angles.Zero;
		AngleDiff2 = Angles.Zero;
		if ( Controller.IsValid() ) Controller.EyeAngles = ang.WithRoll( 0f );
	}

	/// <summary>Rotates a local screen-space (pitch, yaw) recoil/punch delta by camera roll so recoil always kicks UP relative to your rolled eyes.</summary>
	public static Angles RotateAnglesDeltaByRoll( Angles delta, float rollDeg )
	{
		if ( !float.IsFinite( rollDeg ) || MathF.Abs( rollDeg ) < 0.01f ) return delta;
		float rad = rollDeg * (MathF.PI / 180f);
		float c = MathF.Cos( rad );
		float s = MathF.Sin( rad );
		return new Angles( delta.pitch * c - delta.yaw * s, delta.pitch * s + delta.yaw * c, delta.roll );
	}

	public void AddEyeAnglesDelta( Angles delta )
	{
		if ( !IsFiniteAngles( delta ) ) return;
		if ( Fake?.IsFaked ?? false )
		{
			if ( !_hasFakeCamRot )
			{
				_fakeCamRot = _eyeAngles.ToRotation().Normal;
				_hasFakeCamRot = true;
			}
			_fakeCamRot = (_fakeCamRot * delta.ToRotation()).Normal;
			_eyeAngles = FakeEyeAngles( _fakeCamRot );
			if ( Controller.IsValid() ) Controller.EyeAngles = _eyeAngles.WithRoll( 0f );
			return;
		}
		_eyeAngles += delta;
		_eyeAngles.pitch = _eyeAngles.pitch.Clamp( -89f, 89f );
		if ( Controller.IsValid() ) Controller.EyeAngles = _eyeAngles.WithRoll( 0f );
	}

	// Preserve the full view basis in the existing Angles packet. Rotation.Angles() snaps
	// near-vertical views to the pole, dropping both the small tilt and its roll.
	private static Angles FakeEyeAngles( Rotation view )
	{
		var forward = view.Forward;
		if ( MathF.Abs( forward.z ) < 0.999f ) return view.Angles();

		float horizontal = forward.WithZ( 0f ).Length;
		if ( horizontal < 0.00001f ) return view.Angles();

		const float toDegrees = 180f / MathF.PI;
		float yaw = MathF.Atan2( forward.y, forward.x ) * toDegrees;
		float pitch = MathF.Atan2( -forward.z, horizontal ) * toDegrees;
		var level = new Angles( pitch, yaw, 0f ).ToRotation();
		float roll = MathF.Atan2( Vector3.Dot( view.Up, level.Right ), Vector3.Dot( view.Up, level.Up ) );
		return new Angles( pitch, yaw, roll * toDegrees );
	}

	// Only carry the twist around the spine into the view. A blocked roll gives
	// zero camera motion, and the mouse still turns freely relative to the body.
	private void FollowFloorRoll( Rotation? previousSpine )
	{
		if ( ZConVars.RagdollCombat || Input.Down( "Left" ) == Input.Down( "Right" )
			|| ZKeybinds.Down( "LeanLeft" ) || ZKeybinds.Down( "LeanRight" )
			|| Fake.IsGrabbingLeft || Fake.IsGrabbingRight || Input.Down( "Use" ) ) return;

		var def = Inventory?.ActiveDef;
		if ( def?.IsFirearm == true && (IsAiming || Input.Down( "attack2" ) || IsRestingBipod) ) return;
		if ( def?.Category == ZWeaponCategory.Melee && (Input.Down( "attack1" ) || Input.Down( "attack2" )) ) return;
		if ( !TryGetBoneWorld( "spine_2", out var spine, out bool valve ) ) return;

		_floorRollSpine = spine.Rotation;
		if ( !previousSpine.HasValue || !_hasFakeCamRot ) return;
		var change = (spine.Rotation * previousSpine.Value.Inverse).Normal;
		var axis = valve ? spine.Rotation.Forward : spine.Rotation.Up;
		float twist = Vector3.Dot( new Vector3( change.x, change.y, change.z ), axis );
		var v = axis * twist;
		if ( MathF.Abs( change.w ) > 0.001f && float.IsFinite( twist ) )
			_fakeCamRot = (new Rotation( v.x, v.y, v.z, change.w ).Normal * _fakeCamRot).Normal;
	}

	/// <summary>Integrates 6-DOF local-axis mouse pitch/yaw, lean roll, recoil, and gentle upright-only roll leveling into _fakeCamRot (exact Z-City 360° fake camera).</summary>
	private void StepFakeLookQuaternion( float dxDeg, float dyDeg, float leanLerp, bool aimingGun, Angles fakeVpDelta )
	{
		if ( !_hasFakeCamRot )
		{
			_fakeCamRot = _eyeAngles.ToRotation().Normal;
			_hasFakeCamRot = true;
		}

		if ( fakeVpDelta != Angles.Zero )
			_fakeCamRot = (_fakeCamRot * new Angles( fakeVpDelta.pitch, fakeVpDelta.yaw, 0f ).ToRotation()).Normal;

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		float dt66 = dt * 66f;

		// Gentle upright horizon assist ONLY when upright (within 60 deg of WorldUp) and NOT pitching steeply toward zenith/nadir
		// (matching cl_fake.lua:157 <60 deg check so pitching 360° endlessly up/over-the-top/upside-down has ZERO resistance or snap!)
		if ( !_floorRollSpine.HasValue && MathF.Abs( leanLerp ) <= 0.02f && (ZConVars.ShittyFake || aimingGun)
			&& _fakeCamRot.Up.z > 0.5f && MathF.Abs( _fakeCamRot.Forward.z ) < 0.80f )
		{
			Vector3 fwd = _fakeCamRot.Forward;
			Vector3 projUp = Vector3.Up - fwd * Vector3.Dot( Vector3.Up, fwd );
			if ( projUp.LengthSquared > 0.01f )
			{
				projUp = projUp.Normal;
				float rollErrDeg = MathF.Atan2( Vector3.Dot( projUp, _fakeCamRot.Right ), Vector3.Dot( projUp, _fakeCamRot.Up ) ) * (180f / MathF.PI);
				float tLevel = ZMath.LerpFrameTime( aimingGun ? 0.06f : 0.015f, dt );
				_fakeCamRot = (_fakeCamRot * new Angles( 0f, 0f, rollErrDeg * tLevel ).ToRotation()).Normal;
			}
		}

		// Exact cl_fake.lua:167-172 local-axis 6-DOF quaternion integration: q = q * q_pitch * q_yaw * q_roll
		float dRoll = MathF.Abs( leanLerp ) > 0.02f ? (leanLerp * 0.55f * dt66) : 0f;
		var qPitch = new Angles( dyDeg, 0f, 0f ).ToRotation();
		var qYaw = new Angles( 0f, -dxDeg, 0f ).ToRotation();
		var qRoll = new Angles( 0f, 0f, dRoll ).ToRotation();
		_fakeCamRot = (_fakeCamRot * qPitch * qYaw * qRoll).Normal;

		if ( IsRestingBipod )
		{
			var a = _fakeCamRot.Angles();
			a.roll = Math.Clamp( ZMath.NormalizeAngle( a.roll ), -15f, 15f );
			_fakeCamRot = a.ToRotation().Normal;
		}
	}

	public void SetViewPunchAngles( Angles ang ) { if ( IsFiniteAngles( ang ) ) _vp1 = ang; }
	public void SetViewPunchVelocity( Angles ang ) { if ( IsFiniteAngles( ang ) ) _vp1Vel = ang * 20f; }
	public void AddCameraPunch( Angles ang ) { if ( IsFiniteAngles( ang ) ) _vp1Vel += ang * 20f; }
	public void AddGunPunch( Angles ang ) { if ( IsFiniteAngles( ang ) ) _vp2Vel += ang * 20f; }
	public void AddViewPunch3( Angles ang ) { if ( IsFiniteAngles( ang ) ) _vp3Vel += ang * 20f; }
	public void AddViewPunch4( Angles ang ) { if ( IsFiniteAngles( ang ) ) _vp4Vel += ang * 20f; }

	public void AddScreenShake( Vector3 pos, float amplitude, float frequency, float duration, float radius, bool airShake = false )
	{
		if ( !IsLocalHuman || duration <= 0.01f ) return;
		if ( _screenShakes.Count >= 16 ) _screenShakes.RemoveAt( 0 );
		_screenShakes.Add( new ScreenShakeItem
		{
			Pos = pos,
			Amplitude = amplitude,
			Frequency = Math.Clamp( frequency, 1f, 99f ),
			Duration = duration,
			Radius = MathF.Max( radius, 1f ),
			AirShake = airShake,
			Created = Time.Now,
			Normal = ZMath.VectorRand( -1f, 1f )
		} );
	}

	/// <summary>Exact cl_utility.lua:348-350 Suppress(force): pure suppression accumulator with no spurious ViewPunch or crack SFX.</summary>
	public void AddSuppressionRaw( float amount )
	{
		if ( !float.IsFinite( amount ) ) return;
		_suppression = Math.Clamp( _suppression + amount, 0f, 10f );
	}

	[Rpc.Owner]
	public void ClientAddSuppressionRawRpc( float amount )
	{
		if ( !IsLocalHuman || Application.IsDedicatedServer ) return;
		AddSuppressionRaw( amount );
	}

	public void AddSuppression( float amount )
	{
		if ( !float.IsFinite( amount ) ) return;
		_suppression = Math.Clamp( _suppression + amount, 0f, 10f );
		// Small continuous calls (e.g. >700 HU/s fall wind 0.05f) match Lua Suppress(0.05) without injecting extra ViewPunch
		if ( amount < 0.15f ) return;
		if ( ZConVars.SuppressionViewPunch )
		{
			var ang = new Angles( Game.Random.Float( -1.2f, 1.2f ), Game.Random.Float( -1.5f, 1.5f ), Game.Random.Float( -1f, 1f ) )
				* Math.Clamp( amount * 0.25f, 0.05f, 1.5f );
			AddCameraPunch( ang * (0.5f * VisualEffectStrengthMul) );
			AddGunPunch( ang * (-0.25f * VisualEffectStrengthMul) );
		}
		if ( amount >= 0.7f && !(Armor?.MutesTinnitus ?? false) )
			ZGModContent.PlayRandomMountedSound( ZGModAssets.DistantCracks, null, Math.Clamp( amount * 0.3f, 0.25f, 0.85f ), Game.Random.Float( 0.9f, 1.12f ) );
	}

	/// <summary>Exact cl_utility.lua:274-279 global >5000 HU supersonic distant crack (independent of <180 HU near-miss).</summary>
	[Rpc.Owner]
	public void ClientPlayDistantCrackRpc( Vector3 startPos, Vector3 hitPos )
	{
		if ( !IsLocalHuman || Application.IsDedicatedServer ) return;
		if ( Time.Now - _lastDistantCrackTime < 0.03f ) return;
		_lastDistantCrackTime = Time.Now;
		var eyePos = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : GetEyeTransform().Position;
		var soundPos = Vector3.Lerp( startPos, hitPos, 0.35f );
		var midPos = Vector3.Lerp( startPos, hitPos, 0.5f );
		_ = PlayDelayedDistantCrackAsync( soundPos, eyePos.Distance( midPos ) / 17836f );
	}

	/// <summary>Exact cl_utility.lua:288-343 near-miss quad-stacked sonic crack + 20ms whiz + full directional suppression viewpunch.</summary>
	[Rpc.Owner]
	public void ClientApplyNearMissRpc( float suppAmt, float invD, float damage, float speedMeters, Vector3 closest, Vector3 bulletDir, float originDist, float badass )
	{
		if ( !IsLocalHuman || Application.IsDedicatedServer ) return;
		_suppression = Math.Clamp( _suppression + suppAmt, 0f, 10f );
		bool subsonic = speedMeters > 0f && speedMeters <= 340f;
		var crackPos = closest - bulletDir * 25f;
		int mr = Game.Random.Int( 1, 9 );
		// Exact cl_utility.lua:311-313: 20ms delayed subsonic whiz separates cleanly from the initial supersonic crack
		_ = PlayDelayedSubsonicWhizAsync( crackPos, mr );
		if ( !subsonic )
		{
			var pool = damage >= 50f ? ZGModAssets.HeavyCracks : damage >= 30f ? ZGModAssets.MedCracks : ZGModAssets.LightCracks;
			// Exact cl_utility.lua:315-318: pick ONE clip and quad-stack it across 4 channels for crisp punch
			if ( pool is { Length: > 0 } )
			{
				string chosenCrack = pool[Game.Random.Int( 0, pool.Length - 1 )];
				for ( int s = 0; s < 4; s++ )
					ZGModContent.TryPlayMountedSound( chosenCrack, crackPos, 0.68f, Game.Random.Float( 0.98f, 1.02f ), 2400f );
			}
			if ( originDist > 5000f && Time.Now - _lastDistantCrackTime >= 0.03f )
			{
				_lastDistantCrackTime = Time.Now;
				_ = PlayDelayedDistantCrackAsync( closest, originDist / 17836f );
			}
		}
		if ( ZConVars.SuppressionViewPunch )
		{
			var eye = GetEyeTransform();
			var localPos = (eye.Position - closest).Normal;
			float denom = MathF.Max( invD * 30f, 1f );
			float bDmg = MathF.Max( damage / 15f, 1f );
			// Exact cl_utility.lua:333-340: full 1.0x VP1 and -0.5x VP2 (only sanity-clamped at ±35° against extreme values)
			var angUse = new Angles( -Vector3.Dot( localPos, eye.Up ) / denom, -Vector3.Dot( localPos, eye.Right ) / denom, 0f ) * (badass * bDmg);
			angUse.pitch = Math.Clamp( angUse.pitch, -35f, 35f );
			angUse.yaw = Math.Clamp( angUse.yaw, -35f, 35f );
			AddCameraPunch( angUse * VisualEffectStrengthMul );
			AddGunPunch( angUse * (-0.5f * VisualEffectStrengthMul) );
		}
	}

	private async Task PlayDelayedSubsonicWhizAsync( Vector3 pos, int variant )
	{
		try
		{
			await Task.DelaySeconds( 0.02f );
			if ( !IsValid || !Scene.IsValid() ) return;
			ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/weapons/bullets/fx/subsonic_0{variant}.wav.vsnd", pos, 0.72f, 1f, 900f );
		}
		catch { }
	}

	private async Task PlayDelayedDistantCrackAsync( Vector3 pos, float delay )
	{
		try
		{
			await Task.DelaySeconds( Math.Clamp( delay, 0.02f, 4f ) );
			if ( !IsValid || !Scene.IsValid() ) return;
			ZGModContent.PlayRandomMountedSound( ZGModAssets.DistantCracks, pos, 0.55f, Game.Random.Float( 0.94f, 1.06f ), 8000f );
		}
		catch { }
	}

	private async Task PlayDelayedNvgPunchAsync()
	{
		try
		{
			await Task.DelaySeconds( 0.6f );
			if ( !IsValid || !Scene.IsValid() ) return;
			if ( Organism.IsValid() && Organism.Alive && Armor?.NvgActive == true )
				AddGunPunch( new Angles( 1f, 1f, -2f ) );
		}
		catch { }
	}

	public float CalculateConsciousnessMul()
	{
		var org = Organism;
		float c = 1f;
		if ( org.IsValid() )
		{
			c *= org.Consciousness;
			c *= Math.Clamp( org.Blood / 4000f, 0.5f, 1f );
			c *= Math.Clamp( org.O2 / 20f, 0.5f, 1f );
			c *= 1f - org.Disorientation / 10f;
		}
		return Math.Clamp( (c - 1f) * 3f + 1f, 0.4f, 1f );
	}

	private bool GetCoolCameraBool() => ZConVars.CoolCamera && (Organism?.Alive ?? false);

	private static void StepSpring( ref Angles ang, ref Angles vel, float ft, float consMul )
	{
		if ( ang == Angles.Zero && vel == Angles.Zero ) return;
		ang += vel * ft;
		float damping = MathF.Max( 0f, 1f - (PunchDamping * ft) * consMul );
		vel *= damping;
		float spring = PunchSpring * ft * consMul;
		vel -= ang * spring;
		ang.pitch = Math.Clamp( ang.pitch, -89f, 89f );
		ang.yaw = Math.Clamp( ang.yaw, -179f, 179f );
		ang.roll = Math.Clamp( ang.roll, -89f, 89f );
		if ( MathF.Abs( ang.pitch ) + MathF.Abs( ang.yaw ) + MathF.Abs( ang.roll ) < 0.0001f
			&& MathF.Abs( vel.pitch ) + MathF.Abs( vel.yaw ) + MathF.Abs( vel.roll ) < 0.0001f )
		{
			ang = Angles.Zero;
			vel = Angles.Zero;
		}
	}

	private Angles StepViewPunch( bool applyToEyeAngles )
	{
		float ft = ZMath.FtLerped;
		float consMul = CalculateConsciousnessMul();
		StepSpring( ref _vp1, ref _vp1Vel, ft, consMul );
		StepSpring( ref _vp2, ref _vp2Vel, ft, consMul );
		StepSpring( ref _vp3, ref _vp3Vel, ft, consMul );
		StepSpring( ref _vp4, ref _vp4Vel, ft, consMul );

		if ( Organism.IsValid() && !Organism.Alive )
		{
			_vp1 = _vp1Vel = Angles.Zero;
			_vp2 = _vp2Vel = Angles.Zero;
		}

		float consRev = 1f - consMul;
		var vp4Weighted = _vp4 * consRev;
		var add = (_vp1 - _vp1Last) + (_vp2 - _vp2Last) + (_vp3 - _vp3Last) + (vp4Weighted - _vp4LastWeighted);
		if ( Organism.IsValid() && Organism.Otrub ) add = Angles.Zero;

		if ( applyToEyeAngles )
		{
			_eyeAngles += add;
			if ( !(Fake?.IsFaked ?? false) )
				_eyeAngles.pitch = _eyeAngles.pitch.Clamp( -89f, 89f );
			if ( Controller.IsValid() ) Controller.EyeAngles = _eyeAngles.WithRoll( 0f );
		}

		_vp1Last = _vp1;
		_vp2Last = _vp2;
		_vp3Last = _vp3;
		_vp4LastWeighted = vp4Weighted;
		return add;
	}

	private float ComputeMouseSensitivity()
	{
		var org = Organism;
		bool faked = Fake?.IsFaked ?? false;
		bool isRunning = Input.Down( "Run" ) && GetVelocity().Length >= 10f && !IsCrouching && !faked;
		float wepMul = 1f;
		if ( EffectiveAiming )
		{
			bool hasOptic = Weapons?.IsUsingOptic ?? false;
			bool dualBackup = Weapons?.UsingBackupSight ?? false;
			if ( hasOptic && !dualBackup )
			{
				float zFov = Weapons?.CurrentOpticFov ?? 20f;
				wepMul = MathF.Min( zFov / 60f, 0.5f ) * Math.Clamp( ZConVars.ZoomSensitivity, 0.05f, 3f );
			}
			else
			{
				wepMul = 0.4f * Math.Clamp( ZConVars.ZoomSensitivity, 0.05f, 3f );
			}
		}

		if ( LegKickUntil > Time.Now && (Networking.IsHost || LegKickUntil - Time.Now < 2.0f) )
			return Math.Clamp( 1f - (LegKickUntil - Time.Now) * 2f, 0.02f, 1f );

		float brainAdj = org.IsValid() && org.BrainNorm > 0.05f
			? Math.Clamp( (org.BrainNorm - 0.05f) * MathF.Sin( Time.Now ) * 20f, -2f, 2f ) * (0.25f * VisualEffectStrengthMul)
			: 0f;
		float stunRem = org.IsValid() ? MathF.Max( org.StunUntil - Time.Now, 0f ) : 0f;
		if ( !Networking.IsHost && stunRem > 10f ) stunRem = 0f;
		float stunMul = org.IsValid() ? MathF.Max( 1f - stunRem / 3f, 0f ) : 1f;
		float imm = org.IsValid() ? MathF.Max( 1f / (org.Immobilization / 30f + 1f), 0.4f ) : 1f;

		bool furryQuad = isRunning && Input.Down( "Walk" ) && GetVelocity().LengthSquared >= 10000f && Inventory?.ActiveWeaponId == "weapon_hands_sh";
		float baseMul = furryQuad ? MathF.Max( (PlayerClass == ZPlayerClassId.Furry ? 0.2f : 0.25f) * imm, 0.2f ) : (isRunning ? 0.5f * imm : imm);
		return Math.Clamp( baseMul * wepMul * stunMul + brainAdj, 0.02f, 2f );
	}

	private void FlushLocalEyeAnglesNet()
	{
		// Host local player updates its own authoritative aim directly; remote clients bundle eye angles into the unified input packet.
		if ( Networking.IsHost )
			SyncedEyeAngles = _eyeAngles;
	}

	private void TickLocalLookInput()
	{
		var previousSpine = _floorRollSpine;
		_floorRollSpine = null;
		bool alive = Organism.IsValid() && Organism.Alive;
		bool otrub = Organism.IsValid() && Organism.Otrub;
		if ( !alive || otrub || AnyMenuOpen || RoundEndMenuOpen || ZScoreboard.IsOpen )
		{
			// Smoothly recenter freelook even while menus/scoreboard are open or unconscious (prevents stuck twisted head)
			if ( MathF.Abs( _lookX ) > 0f || MathF.Abs( _lookY ) > 0f )
			{
				_lookX = ZMath.LerpFT( 0.1f, _lookX, 0f );
				_lookY = ZMath.LerpFT( 0.1f, _lookY, 0f );
				if ( MathF.Abs( _lookX ) <= 0.01f ) _lookX = 0f;
				if ( MathF.Abs( _lookY ) <= 0.01f ) _lookY = 0f;
			}
			// Keep CoolCamera converging while a menu or scoreboard is open (cl_fake.lua:24-28)
			if ( alive && !otrub && Fake?.IsFaked != true && GetCoolCameraBool() && _hasRealAngle )
			{
				var vpAll = _vp1 + _vp2 + _vp3 + ViewPunch4;
				float mult = Math.Clamp( ZConVars.CoolCameraLerpMult, 0.05f, 5f );
				_realAngleLerp = ZMath.LerpAngleFT( 0.09f * mult, _realAngleLerp, _realAngle );
				_eyeAngles = _realAngleLerp + vpAll;
				_eyeAngles.pitch = Math.Clamp( _eyeAngles.pitch, -89f, 89f );
				_coolDiff = ZMath.LerpAngleFT( 0.02f, _coolDiff, Angles.Zero );
				if ( Controller.IsValid() ) Controller.EyeAngles = _eyeAngles.WithRoll( 0f );
				FlushLocalEyeAnglesNet();
			}
			return;
		}

		var look = Input.AnalogLook;
		float sens = ComputeMouseSensitivity();
		// Map s&box degrees delta back to GLua raw mouse units (1 deg ≈ 50 units in cl_fake.lua `x/50`)
		float dyDeg = look.pitch * sens;
		float dxDeg = -look.yaw * sens;
		float x = dxDeg * 50f;
		float y = dyDeg * 50f;

		bool faked = Fake?.IsFaked ?? false;
		// In fake, CoolCamera is visual only. Physics, weapon handling and shot RPCs
		// must all receive the same unsmoothed rotation, including after a full turn.
		bool cc = !faked && GetCoolCameraBool();
		var angle = _eyeAngles;

		if ( cc )
		{
			if ( !_hasRealAngle )
			{
				_realAngle = angle;
				_realAngleLerp = angle;
				_coolDiff = Angles.Zero;
				_hasRealAngle = true;
			}
			var vpAll = _vp1 + _vp2 + _vp3 + ViewPunch4;
			_coolDiff += _realAngleLerp + vpAll - angle;
			_coolDiff = ZMath.NormalizeAngles( _coolDiff );
			_coolDiff.roll = 0f;
			_realAngle = ZMath.NormalizeAngles( _realAngle - _coolDiff );
			_realAngle.pitch = Math.Clamp( _realAngle.pitch, -89f, 89f );
			angle = _realAngle;
		}
		else
		{
			_hasRealAngle = false;
		}

		// +altlook freelook (cl_camera.lua:656-676)
		bool altLook = ZKeybinds.Down( "AltLook" );
		if ( altLook )
		{
			_lookX = Math.Clamp( _lookX + x * 0.015f, -55f, 55f );
			_lookY = Math.Clamp( _lookY + y * 0.015f, -45f, 45f );
			x = 0f; y = 0f;
		}
		else
		{
			_lookX = ZMath.LerpFT( 0.1f, _lookX, 0f );
			_lookY = ZMath.LerpFT( 0.1f, _lookY, 0f );
			if ( MathF.Abs( _lookX ) <= 0.01f ) _lookX = 0f;
			if ( MathF.Abs( _lookY ) <= 0.01f ) _lookY = 0f;
		}

		// Variable optic zoom via Alt + mouseY (cl_optics.lua:15, 273: net scale y / 240)
		if ( EffectiveAiming && Input.Down( "Walk" ) && Weapons is { HasVariableOptic: true } && !(Weapons.UsingBackupSight) )
		{
			Weapons.AdjustOpticZoom( y / 240f );
			y = 0f;
		}

		// Brain damage 100-entry delayed mouse FIFO (cl_main.lua:1054-1069)
		bool overrideAngle = false;
		float fakeX = x, fakeY = y;
		if ( Organism.BrainNorm > 0.1f )
		{
			_brainMouseFifo.Enqueue( (x, y) );
			while ( _brainMouseFifo.Count > 100 ) _brainMouseFifo.Dequeue();
			var (px, py) = _brainMouseFifo.Peek();
			float amt = Math.Clamp( Organism.BrainNorm / 0.3f, 0f, 1f ) * VisualEffectStrengthMul;
			float xa = MathX.Lerp( x, px, amt );
			float ya = MathX.Lerp( y, py, amt );
			if ( !faked )
			{
				angle.pitch = Math.Clamp( angle.pitch + y / 100f + ya / 100f, -89f, 89f );
				angle.yaw = ZMath.NormalizeAngle( angle.yaw - x / 100f - xa / 100f );
				overrideAngle = true;
			}
			else
			{
				// Feed blended delayed mouse directly into 6-DOF quaternion without double-applying mouse delta
				fakeX = (x + xa) * 0.5f;
				fakeY = (y + ya) * 0.5f;
			}
		}
		else if ( _brainMouseFifo.Count > 0 )
		{
			_brainMouseFifo.Clear();
		}

		// In fake ragdoll, drive ViewPunchThink here once per tick (cl_fake.lua:98-102); applied in local quaternion space inside StepFakeLookQuaternion
		Angles fakeVpDelta = Angles.Zero;
		if ( faked && _lastViewpunchTickTime != Time.Now )
		{
			_lastViewpunchTickTime = Time.Now;
			fakeVpDelta = StepViewPunch( applyToEyeAngles: false );
		}

		// Weapon-weight mouse-drag inertia -> ViewPunch3 (cl_fake.lua:111-115)
		float consRev = 1f - CalculateConsciousnessMul();
		float wepWeight = Weapons?.GetVisualWeight() ?? (Inventory?.ActiveDef?.Weight ?? 0f);
		if ( wepWeight > 0f || Organism.LArmAmputated || consRev > 0.3f )
		{
			float w = Math.Clamp( wepWeight, 0f, 10f );
			float mul = w / 3f / MathF.Max( 1f - consRev * 0.5f, 0.25f )
				* (Organism.LArmAmputated ? 4f : 1f)
				* (Organism.RArmAmputated ? 2f : 1f);
			AddViewPunch3( new Angles( -y / 800f, x / 800f, 0f ) * mul );
		}

		// Mouse swing -> ViewPunch4 (cl_fake.lua:117)
		AddViewPunch4( new Angles( y / 800f, -x / 800f, -x / 50f ) * 0.1f );

		if ( !faked )
		{
			if ( _hasFakeCamRot )
			{
				// Cleanly unwind any upside-down / >90° fake orientation back into upright standing pitch/yaw (roll unwinds smoothly via IsGettingUp)
				var fwd = _fakeCamRot.Forward;
				float standPitch = Math.Clamp( -MathF.Asin( Math.Clamp( fwd.z, -1f, 1f ) ) * (180f / MathF.PI), -89f, 89f );
				float standYaw = (fwd.x * fwd.x + fwd.y * fwd.y) > 0.0004f
					? MathF.Atan2( fwd.y, fwd.x ) * (180f / MathF.PI)
					: ZMath.NormalizeAngle( angle.yaw );
				angle = new Angles( standPitch, ZMath.NormalizeAngle( standYaw ), ZMath.NormalizeAngle( _fakeCamRot.Angles().roll ) );
				_hasFakeCamRot = false;
			}
			float targetRoll = _leanLerp * 10f;
			if ( Fake.IsValid() && Fake.IsGettingUp && MathF.Abs( ZMath.AngleDifference( targetRoll, angle.roll ) ) > 0.1f )
				angle.roll = ZMath.LerpAngleFT( 0.1f, new Angles( 0f, 0f, angle.roll ), new Angles( 0f, 0f, targetRoll ) ).roll;
			else
				angle.roll = targetRoll;
			if ( !overrideAngle )
			{
				angle.pitch = Math.Clamp( angle.pitch + y / 50f, -89f, 89f );
				angle.yaw = ZMath.NormalizeAngle( angle.yaw - x / 50f );
			}
		}
		else
		{
			// Physical head lock discards input during a tumble instead of accumulating it.
			if ( _deathLerp > 0.85f )
			{
				_fakeCamRot = GetFakeEyesTransform().Rotation.Normal;
				_hasFakeCamRot = true;
			}
			else
			{
				bool aimingGun = (Inventory?.ActiveDef?.IsFirearm ?? false) && (IsAiming || Input.Down( "attack2" ) || NetInputAttack2);
				FollowFloorRoll( previousSpine );
				StepFakeLookQuaternion( fakeX / 50f, fakeY / 50f, _floorRollSpine.HasValue ? 0f : _leanLerp, aimingGun, fakeVpDelta );
			}
			angle = FakeEyeAngles( _fakeCamRot );
		}

		// Bipod mouse restriction: pitch [-30, +15], yaw [-30, +30] (shared.lua:2691-2718)
		if ( IsRestingBipod )
		{
			var (_, loc) = ZMath.WorldToLocal( Vector3.Zero, angle, Vector3.Zero, RestAngles );
			loc.pitch = Math.Clamp( ZMath.NormalizeAngle( loc.pitch ), -30f, 15f );
			loc.yaw = Math.Clamp( ZMath.NormalizeAngle( loc.yaw ), -30f, 30f );
			(_, angle) = ZMath.LocalToWorld( Vector3.Zero, loc, Vector3.Zero, RestAngles );
			if ( faked ) _fakeCamRot = angle.ToRotation().Normal;
		}

		if ( cc )
		{
			_realAngle = angle;
			float mult = Math.Clamp( ZConVars.CoolCameraLerpMult, 0.05f, 5f );
			_realAngleLerp = ZMath.LerpAngleFT( 0.09f * mult, _realAngleLerp, _realAngle );
			var vpAll = _vp1 + _vp2 + _vp3 + ViewPunch4;
			angle = _realAngleLerp + vpAll;
			angle.pitch = Math.Clamp( angle.pitch, -89f, 89f );
			_realAngle = ZMath.NormalizeAngles( _realAngle + _coolDiff );
			_realAngle.pitch = Math.Clamp( _realAngle.pitch, -89f, 89f );
			_coolDiff = ZMath.LerpAngleFT( 0.02f, _coolDiff, Angles.Zero );
		}

		_eyeAngles = angle;
		if ( Controller.IsValid() ) Controller.EyeAngles = _eyeAngles.WithRoll( 0f );
		FlushLocalEyeAnglesNet();
	}

	private void TickLocalCameraEffects()
	{
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.1f );
		ZMath.UpdateFrameTime( dt );

		bool faked = Fake?.IsFaked ?? false;
		if ( !faked )
			StepViewPunch( applyToEyeAngles: true );
		else
		{
			// Guarantee ViewPunch springs keep decaying even when AnyMenuOpen, Otrub, or dead while faked
			if ( _lastViewpunchTickTime != Time.Now )
			{
				_lastViewpunchTickTime = Time.Now;
				StepViewPunch( applyToEyeAngles: false );
			}
		}

		// Subtle standing arm-injury / adrenaline tremor into VP2 (homigrad_base/cl_camera.lua:247-277)
		var org = Organism;
		bool alive = org.IsValid() && org.Alive;
		if ( alive && !org.Otrub && (Inventory?.ActiveDef?.IsFirearm ?? false) )
		{
			bool oneHandPosture = WeaponPosture is 7 or 8;
			float shakeMul = ((org.LArm > 0.75f && !oneHandPosture ? org.LArm - 0.75f : 0f)
				+ (org.RArm > 0.1f ? org.RArm - 0.1f : 0f)) * 0.25f;
			float breathMul = org.HoldingBreath ? (0.1f + (org.RArm > 0.1f ? (org.RArm - 0.1f) * 0.25f : 0f)) : 1f;
			var addView = new Angles(
				Game.Random.Float( -shakeMul - 0.02f, shakeMul + 0.02f ),
				Game.Random.Float( -shakeMul - 0.02f, shakeMul + 0.02f ),
				0f ) * (breathMul * VisualEffectStrengthMul);
			AddGunPunch( addView );

			if ( (PlayerData?.Karma ?? 100f) < 70f )
				AddGunPunch( ZMath.AngleRand( -0.1f, 0.1f ) * ((1f - (PlayerData?.Karma ?? 100f) / 60f) * VisualEffectStrengthMul) );
		}

		// Smoothly decay stuck lean when menus/scoreboard are open or player is unconscious/dead
		if ( AnyMenuOpen || RoundEndMenuOpen || ZScoreboard.IsOpen || !alive || (org?.Otrub ?? false) )
		{
			if ( MathF.Abs( _localLean ) > 0f )
			{
				_localLean = MathX.Lerp( _localLean, 0f, ZMath.LerpFrameTime( 0.075f, Math.Min( dt, 0.05f ) ) );
				if ( MathF.Abs( _localLean ) < 0.01f ) _localLean = 0f;
			}
		}

		// Sync lean_lerp
		_leanLerp = MathF.Abs( _localLean ) < 0.01f ? 0f : _localLean;

		float now = Time.Now;
		if ( alive )
		{
			if ( org.GodMode )
			{
				_suppression = 0f;
				FlashBlind = 0f;
				_flashPeakWhite = 0f;
				_prevFlashBlind = 0f;
				_hitFlashLerp = 0f;
				_otrubFadeLerp = 0f;
				_otrubWakeUntil = 0f;
			}
			else
			{
				_suppression = MathX.Lerp( _suppression, 0f, Math.Clamp( 0.25f * dt, 0f, 1f ) );
				if ( _suppression < 0.005f ) _suppression = 0f;

				// Bridge synced Organism flash remaining (clock-skew-safe across Host/Client) -> FlashBlind!
				float flashRem = org.GetFlashBlindRemaining();
				float syncFlash = flashRem > 0f ? Math.Clamp( flashRem / 2.5f, 0f, 1.5f ) : 0f;
				FlashBlind = MathF.Max( MathF.Max( 0f, FlashBlind - dt * 0.35f ), syncFlash );
				// Initial blinding white-out flash peak (cl_screeneffects.lua:717-755) decaying over ~0.65s into dark photobleached vision
				if ( FlashBlind > _prevFlashBlind + 0.25f && FlashBlind >= 0.45f )
					_flashPeakWhite = MathF.Max( _flashPeakWhite, Math.Clamp( FlashBlind, 0.55f, 1f ) );
				_flashPeakWhite = MathF.Max( 0f, _flashPeakWhite - dt * 1.55f );
				_prevFlashBlind = FlashBlind;
			}

			// Berserk onset 120x ViewPunch drop burst over 1.33s (cl_berserk.lua:76-80)
			if ( org.BerserkActive && !_wasBerserkActive )
			{
				_wasBerserkActive = true;
				_berserkActiveStart = now;
				_berserkDropBurstEnd = now + (120f / 90f);
				_berserkBurstAccum = 0f;
			}
			else if ( !org.BerserkActive && org.Berserk < 0.0001f )
			{
				_wasBerserkActive = false;
				_berserkActiveStart = -1f;
				_berserkDropBurstEnd = 0f;
			}
			if ( _berserkDropBurstEnd > now )
			{
				_berserkBurstAccum += dt;
				const float bStep = 1f / 90f;
				int bCount = 0;
				while ( _berserkBurstAccum >= bStep && bCount < 3 )
				{
					_berserkBurstAccum -= bStep;
					bCount++;
					AddCameraPunch( ZMath.AngleRand( -1.5f, 1.5f ) * VisualEffectStrengthMul );
				}
			}

			// Noradrenaline onset 90x ViewPunch burst over 0.75s (cl_noradrenaline.lua:57-61)
			bool noradOn = org.NoradrenalineActive || org.Noradrenaline > 0.0001f;
			if ( noradOn && !_wasNoradActive )
			{
				_wasNoradActive = true;
				_noradStartTime = now;
				_noradBurstEnd = now + (90f / 120f);
				_noradBurstAccum = 0f;
			}
			else if ( !noradOn )
			{
				_wasNoradActive = false;
				_noradStartTime = -1f;
				_noradBurstEnd = 0f;
			}
			if ( _noradBurstEnd > now )
			{
				_noradBurstAccum += dt;
				const float nStep = 1f / 120f;
				int nCount = 0;
				while ( _noradBurstAccum >= nStep && nCount < 3 )
				{
					_noradBurstAccum -= nStep;
					nCount++;
					AddCameraPunch( ZMath.AngleRand( -1f, 1f ) * VisualEffectStrengthMul );
				}
			}

			// NVG toggle BlurAfterNVG = 5 + ViewPunch2 flip kicks (sh_equiprender.lua:261-379)
			bool nvgNow = Armor?.NvgActive == true;
			if ( nvgNow != _wasNvgActive )
			{
				_wasNvgActive = nvgNow;
				_nvgBlurFade = 5f;
				if ( nvgNow )
					_ = PlayDelayedNvgPunchAsync();
				else
					AddGunPunch( new Angles( -2f, -1f, 2f ) );
			}
			if ( _nvgBlurFade > 0f )
			{
				_nvgBlurFade = MathX.Lerp( _nvgBlurFade, 0f, Math.Clamp( 0.5f * dt, 0f, 1f ) );
				if ( _nvgBlurFade < 0.01f ) _nvgBlurFade = 0f;
			}

			// Acute hit flash detector (crisp ~0.28s crimson edge/blur/contrast pop on fresh gunshot/melee impact, never stuck)
			float painDelta = org.PainAdd - _prevPainAdd;
			float shockDelta = org.Shock - _prevShock;
			bool freshHit = painDelta > 2.0f || shockDelta > 3.0f
				|| (org.LastHitTime > _lastHitSeenTime + 0.01f && now - org.LastHitTime < 0.25f);
			if ( freshHit )
			{
				float hitAmp = Math.Clamp( MathF.Max( painDelta / 18f, shockDelta / 22f ), 0.35f, 1f );
				_hitFlashLerp = MathF.Max( _hitFlashLerp, hitAmp );
			}
			_prevPainAdd = org.PainAdd;
			_prevShock = org.Shock;
			if ( org.LastHitTime > _lastHitSeenTime ) _lastHitSeenTime = org.LastHitTime;
			_hitFlashLerp = MathF.Max( 0f, _hitFlashLerp - dt * 3.5f );

			// Smooth Otrub blackout (0.35s fade-out) & wake-up (0.5s full black hold -> 2.0s InOutSine eye-opening, cl_screeneffects.lua:513)
			if ( org.Otrub )
			{
				_otrubWakeUntil = now + 2.5f;
				_otrubFadeLerp = Math.Clamp( _otrubFadeLerp + dt / 0.35f, 0f, 1f );
			}
			else if ( _otrubWakeUntil > now )
			{
				float wakeRem = _otrubWakeUntil - now;
				_otrubFadeLerp = wakeRem > 2.0f ? 1f : ZMath.InOutSine( Math.Clamp( wakeRem / 2.0f, 0f, 1f ) );
			}
			else
			{
				_otrubFadeLerp = 0f;
			}

			// Exhaustion breathing phase (strictly idle when Stamina >= 35%)
			if ( _ppExhaustLerp > 0.005f )
				_exhaustBreathPhase = (_exhaustBreathPhase + dt * (2.6f + _ppExhaustLerp * 2.2f)) % (MathF.PI * 2f);

			// Concussion / disorientation multi-sine sway (organism/tier_1/cl_main.lua:448-469)
			float rawDis = org.Disorientation + FlashBlind * 5f + (PlayerClass == ZPlayerClassId.HeadcrabZombie ? 100f : 0f);
			float disTarget = MathF.Max( Weapons is { IsSuiciding: true } ? 1.5f : 0f, rawDis );
			_ppDisorientLerp = ZMath.LerpFT( disTarget > _ppDisorientLerp ? 1f : 0.03f, _ppDisorientLerp, disTarget );
			if ( _ppDisorientLerp < 0.005f && disTarget <= 0f ) _ppDisorientLerp = 0f;
			float swayDtScale = Math.Min( dt, 0.05f ) * 60f;
			if ( !org.Otrub && _ppDisorientLerp > 2f )
			{
				float mul = Math.Clamp( (_ppDisorientLerp - 2f) * 2f / 16f, 0f, 0.2f );
				float t = now * 3f;
				float p = MathF.Cos( t ) + MathF.Sin( t * 0.5f ) + MathF.Sin( (t - 5f) * 1.1f );
				float yw = MathF.Sin( t ) + MathF.Cos( t * 0.5f ) + MathF.Sin( (t + 1f) * 1.1f );
				AddCameraPunch( new Angles( p, yw, 0f ) * (mul * 0.125f * swayDtScale * VisualEffectStrengthMul) );
			}
			// Severe blood loss (< 3600 ml) dizzy sway (cl_screeneffects.lua:355-374)
			if ( !org.Otrub && org.Blood < 3600f )
			{
				float bloodDizzy = Math.Clamp( (3600f - org.Blood) / 1400f, 0f, 1f );
				AddCameraPunch( new Angles(
					MathF.Sin( now * 1.3f ) * 0.020f,
					MathF.Cos( now * 0.9f ) * 0.024f,
					MathF.Sin( now * 0.7f ) * 0.030f ) * (bloodDizzy * swayDtScale * VisualEffectStrengthMul) );
			}
			// Opioid overdose / tranquilizer dreamy sway & nausea sway
			if ( !org.Otrub && (org.Analgesia > 1.2f || org.Tranquilizer > 0.1f) )
			{
				float drugSway = Math.Clamp( MathF.Max( (org.Analgesia - 1.2f) / 1.5f, org.Tranquilizer ), 0f, 1f );
				AddCameraPunch( new Angles(
					MathF.Sin( now * 0.85f ) * 0.018f,
					MathF.Cos( now * 0.65f ) * 0.022f,
					MathF.Sin( now * 0.55f ) * 0.028f ) * (drugSway * swayDtScale * VisualEffectStrengthMul) );
			}
			if ( !org.Otrub && _ppNauseaLerp > 0.15f )
			{
				AddCameraPunch( new Angles(
					MathF.Sin( now * 2.1f ) * 0.016f,
					MathF.Cos( now * 1.6f ) * 0.020f,
					0f ) * (_ppNauseaLerp * swayDtScale * VisualEffectStrengthMul) );
			}
		}
		else
		{
			_suppression = 0f;
			FlashBlind = 0f;
			_flashPeakWhite = 0f;
			_prevFlashBlind = 0f;
			_ppDisorientLerp = 0f;
			_ppBloodLossLerp = 0f;
			_ppHypoxLerp = 0f;
			_ppAssimLerp = 0f;
			_ppBurnLerp = 0f;
			_ppPepperLerp = 0f;
			_ppNauseaLerp = 0f;
			_ppExhaustLerp = 0f;
			_exhaustBreathPhase = 0f;
			_hitFlashLerp = 0f;
			_prevPainAdd = 0f;
			_prevShock = 0f;
			_otrubFadeLerp = 0f;
			_hgZoomToggle = false;
			_wasBerserkActive = false;
			_berserkWindupStart = -1f;
			_berserkActiveStart = -1f;
			_berserkDropBurstEnd = 0f;
			_wasNoradActive = false;
			_noradStartTime = -1f;
			_noradBurstEnd = 0f;
			_wasNvgActive = false;
			_nvgBlurFade = 0f;
			_otrubWakeUntil = 0f;
			_waterLerp = 0f;
			_waterBlurLerp = 0f;
			_waterDiveDarkUntil = 0f;
			_lerpFovAdd = 0f;
			_lerpFovAdd2 = 0f;
			_vp1 = _vp1Vel = _vp1Last = Angles.Zero;
			_vp2 = _vp2Vel = _vp2Last = Angles.Zero;
			_vp3 = _vp3Vel = _vp3Last = Angles.Zero;
			_vp4 = _vp4Vel = _vp4LastWeighted = Angles.Zero;
			_duckFraction = 0f;
			OffsetView = Angles.Zero;
			_velocityAdd = Vector3.Zero;
			_velocityAddVel = Vector3.Zero;
			_walkLerped = 0f;
			AngleDiffLocalVec = Vector3.Zero;
			AngleDiffLocalVec2 = Vector3.Zero;
			AngleDiff = Angles.Zero;
			AngleDiff2 = Angles.Zero;
			PosDiff = Vector3.Zero;
			PosDiff2 = Vector3.Zero;
			PosDiff23 = Vector3.Zero;
			PosDiff3 = Vector3.Zero;
			_brainMouseFifo.Clear();
			_screenShakes.Clear();
		}
	}

	private Vector3 HullCheck( Vector3 startPos, Vector3 endPos )
	{
		bool faked = Fake?.IsFaked ?? false;
		// While faked, trace genuinely from neck/torso anchor with ±1.5u hull (> ZNear 1.0, never shoves prone ADS ~4u off iron sights!)
		float half = faked ? 1.5f : 3f;
		var box = new BBox( new Vector3( -half ), new Vector3( half ) );
		SceneTraceResult TraceHull( Vector3 from, Vector3 to )
		{
			var req = Scene.Trace.Box( box, from, to )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" );
			if ( faked && Fake?.RagdollObject.IsValid() == true )
				req = req.IgnoreGameObjectHierarchy( Fake.RagdollObject );
			return req.Run();
		}

		var tr = TraceHull( startPos, endPos );
		if ( !tr.Hit ) return endPos;
		if ( faked && tr.StartedSolid )
		{
			// Multi-vector rescue for wall-grab / corner-pressed ragdolls: try inner torso/pelvis -> endPos first (escapes vertical walls!),
			// then pull back along -eyes.Forward (exits vertical wall), then lift +Up (exits floors) so camera never sees into the void!
			if ( Fake.IsValid() )
			{
				Vector3 innerAnchor = Fake.GetPelvisPosition() + Vector3.Up * 4f;
				if ( Fake.RagdollRenderer.IsValid() )
				{
					var spBo = ZBoneUtil.GetBoneObject( Fake.RagdollRenderer, "ValveBiped.Bip01_Spine2" );
					if ( spBo.IsValid() && float.IsFinite( spBo.WorldPosition.x ) )
						innerAnchor = spBo.WorldPosition;
				}
				var innerTr = TraceHull( innerAnchor, endPos );
				if ( !innerTr.StartedSolid )
					return innerTr.Hit ? innerTr.EndPosition : endPos;

				var eyesFwd = Fake.GetEyesTransform().Rotation.Forward;
				if ( eyesFwd.LengthSquared > 0.01f )
				{
					var backTr = TraceHull( endPos - eyesFwd.Normal * 8f, endPos );
					if ( backTr.Hit && !backTr.StartedSolid )
						return backTr.EndPosition;
				}
			}
			var upTr = TraceHull( endPos + Vector3.Up * 8f, endPos );
			return upTr.Hit && !upTr.StartedSolid ? upTr.EndPosition : endPos;
		}
		return tr.EndPosition;
	}

	/// <summary>1P eye position anchored to ValveBiped Head1/Neck1 (matching hg.eye / sh_utility.lua:783-848 without plunging into chest or collar).</summary>
	public Vector3 GetHgEyePos( Angles aimAng )
	{
		bool faked = Fake?.IsFaked ?? false;
		if ( faked && Fake.IsValid() )
		{
			// Canonical Head1-anchored eye origin (independent of aimAng so Camera and ZWeaponController ADS share 0.00 HU exact origin,
			// cleanly clearing the Neck1 flesh stump & shirt collar in every prone/supine/side-roll orientation!)
			var eyes = Fake.GetEyesTransform();
			float extra = PlayerClass == ZPlayerClassId.Combine ? 3.5f : 0f;
			var pos = eyes.Position + eyes.Rotation.Forward * 1.4f + eyes.Rotation.Up * (0.5f + extra);
			Vector3 hullStart = Fake.TryGetNeckBoneWorld( out var fNeck ) ? fNeck.Position : eyes.Position;
			return HullCheck( hullStart, pos );
		}
		float duckT = Application.IsDedicatedServer ? (IsCrouching ? 1f : 0f) : DuckEased;
		Vector3 rawEye = WorldPosition + Vector3.Up * MathX.Lerp( 64f, 38f, duckT );
		if ( HasGModBody && Retarget.IsValid() )
		{
			float extra = PlayerClass == ZPlayerClassId.Combine ? 4f : 0f;
			// Upright head-socket frame (yaw + lean roll, pitch = 0) + smooth chin-down forward clearance over the V-collar:
			// keeps eye height at authentic ~65.8u standing / ~41.5u crouched, clears Neck1 stump & chest when looking down +85 deg
			// (matching GMod sh_utility.lua:832 chin-down pivot without plunging -Z into chest), and stays 100% locked with ADS ZoomPos!
			float downFrac = Math.Clamp( ZMath.NormalizeAngle( aimAng.pitch ) / 85f, 0f, 1f );
			float fwdOff = 3.2f + downFrac * 3.8f;
			var uprightRot = new Angles( 0f, aimAng.yaw, aimAng.roll ).ToRotation();
			if ( Retarget.TryGetValveBoneWorld( "ValveBiped.Bip01_Head1", out var head ) )
			{
				var pos = head.Position + uprightRot.Up * (2.0f + extra) + uprightRot.Forward * fwdOff;
				Vector3 hullStart = (Fake.IsValid() && Fake.IsGettingUp) ? head.Position : (rawEye - Vector3.Up * 10f);
				return HullCheck( hullStart, pos );
			}
			if ( Retarget.TryGetValveBoneWorld( "ValveBiped.Bip01_Neck1", out var neck ) )
			{
				var pos = neck.Position + uprightRot.Up * (4.8f + extra) + uprightRot.Forward * (fwdOff + 1.8f);
				Vector3 hullStart = (Fake.IsValid() && Fake.IsGettingUp) ? neck.Position : (rawEye - Vector3.Up * 10f);
				return HullCheck( hullStart, pos );
			}
		}
		var leanRot = Rotation.FromYaw( aimAng.yaw );
		var fallback = rawEye + leanRot.Right * ((IsLocalHuman ? _leanLerp : LeanAmount) * 11f);
		return HullCheck( rawEye - Vector3.Up * 10f, fallback );
	}

	private void UpdateCamThings( ref Angles angles )
	{
		bool useQuat = (Fake?.IsFaked == true) && _hasFakeCamRot;
		var eyeAngs = _eyeAngles.WithRoll( 0f );
		var curRot = useQuat ? _fakeCamRot : eyeAngs.ToRotation();
		Angles torso = eyeAngs;
		if ( TryGetBoneWorld( "ValveBiped.Bip01_Spine", out var spTx, out _ ) )
			torso = spTx.Rotation.Angles();

		if ( !_hasCamOld )
		{
			_eyeAnglesOld = eyeAngs;
			_camOldRot = curRot;
			_torsoOld = torso;
			_hasCamOld = true;
		}

		var diff = curRot.Forward - (useQuat ? _camOldRot.Forward : _eyeAnglesOld.ToRotation().Forward);
		var diff2 = torso.ToRotation().Forward - _torsoOld.ToRotation().Forward;
		Angles localAng;
		if ( useQuat )
		{
			localAng = ZMath.NormalizeAngles( (_camOldRot.Inverse * curRot).Angles() );
		}
		else
		{
			var (_, la) = ZMath.WorldToLocal( Vector3.Zero, eyeAngs, Vector3.Zero, _eyeAnglesOld );
			localAng = ZMath.NormalizeAngles( la );
		}
		_torsoOld = torso;

		float fthuy = MathF.Max( 0.0001f, ZMath.FtLerped * 150f );
		AngleDiffLocalVec = ZMath.LerpVectorFT( 0.08f, AngleDiffLocalVec, -diff / fthuy );
		AngleDiffLocalVec2 = ZMath.LerpVectorFT( 0.08f, AngleDiffLocalVec2, -diff2 / fthuy );
		AngleDiff = ZMath.LerpAngleFT( 0.08f, AngleDiff, localAng * (2f / fthuy) );
		AngleDiff2 = ZMath.LerpAngleFT( 0.1f, AngleDiff2, localAng * (2f / fthuy) );

		var vela = -(GetVelocity() / 50f);
		PosDiff = ZMath.LerpVectorFT( 0.15f, PosDiff, vela );
		PosDiff2 = ZMath.LerpVectorFT( 0.05f, PosDiff2, vela );
		var er = useQuat ? _fakeCamRot : _eyeAngles.ToRotation();
		PosDiff23 = er.Right * Math.Clamp( Vector3.Dot( PosDiff2, er.Right ), -4f, 4f )
			+ er.Up * Math.Clamp( Vector3.Dot( PosDiff2, er.Up ), -4f, 4f );
		PosDiff3 = new Vector3( 0f, Vector3.Dot( PosDiff, er.Right ), 0f );

		PosDiff = ZMath.ClampComponents( PosDiff, 2f );
		PosDiff3 = ZMath.ClampComponents( PosDiff3, 5f );
		// Exact cl_camera.lua:628 clamp (10f) so authentic flick lag & RealismCam are never crushed
		AngleDiffLocalVec = ZMath.ClampComponents( AngleDiffLocalVec, 10f );
		AngleDiff = ZMath.ClampComponents( AngleDiff, 10f );
		AngleDiff2 = ZMath.ClampComponents( AngleDiff2, 10f );

		if ( !Input.Down( "Run" ) )
		{
			var ov = OffsetView;
			ov.pitch = Math.Clamp( ov.pitch - AngleDiff2.pitch / 18f, -2f, 2f );
			ov.yaw = Math.Clamp( ov.yaw - AngleDiff2.yaw / 18f, -4f, 4f );
			OffsetView = ov;
		}
		OffsetView = ZMath.LerpAngleFT( 0.001f, OffsetView, Angles.Zero );
		_eyeAnglesOld = eyeAngs;
		_camOldRot = curRot;

		angles.roll -= AngleDiff.yaw * 0.5f;
		// Exact cl_camera.lua:643: angle.roll starts at _leanLerp * 10f (cl_fake.lua:138); subtracting LeanCamMul (default 7) damps roll toward level (+3.9 deg at +1.3 right lean)
		angles.roll -= _leanLerp * Math.Clamp( ZConVars.LeanCamMul, -10, 10 );
	}

	private void ApplyHGAddView( ref Vector3 origin, ref Angles angles )
	{
		var org = Organism;
		if ( !org.IsValid() || !org.Alive )
		{
			MovementInertiaAddView = Angles.Zero;
			return;
		}

		// 1. Breathing origin offset (cl_camera.lua:110-126)
		float breathAmt = MathF.Sin( _breathPhase + 0.8f ) * (
			MathF.Max( (org.Heartbeat / 120f - 1f) * 0.05f, 0f )
			+ Math.Clamp( 1f - MathF.Min( 1f, org.Stamina / MathF.Max( org.StaminaMax * 0.75f, 1f ) ), 0f, 0.5f )
		);
		if ( MathF.Abs( breathAmt ) > 0.0001f )
		{
			var add = new Vector3( 0f, 0f, MathF.Sin( breathAmt + MathF.PI ) * 0.5f );
			if ( TryGetBoneWorld( "ValveBiped.Bip01_Spine", out var spTx, out _ ) )
				add = (spTx.Rotation * Rotation.FromAxis( Vector3.Right, 90f )) * add;
			origin += add;
		}

		// 2. Walk headbob via VP4 (cl_camera.lua:147-173)
		var vel = GetVelocity();
		float vellenLerp = _velocityAdd.Length;
		_walkLerped = ZMath.LerpFT( 0.1f, _walkLerped, vellenLerp * 100f );
		float walk = Math.Clamp( _walkLerped / 100f, 0f, 1f );
		bool onGround = Controller.IsValid() && Controller.IsOnGround;
		_walkTime += walk * Math.Clamp( Time.Delta, 0f, 0.05f ) * 2f * (onGround ? 1f : 0f);
		_velocityAddVel = ZMath.LerpVectorFT( 0.9f, _velocityAddVel * 0.9f, -vel * 0.1f );
		_velocityAdd = ZMath.LerpVectorFT( 0.1f, _velocityAdd, _velocityAddVel );
		float h = _walkTime;
		float x = MathF.Cos( h ) * MathF.Sin( h ) * walk;
		float x2 = x + MathF.Sin( h + 0.25f ) * 0.25f * walk;
		float y2 = MathF.Sin( h ) * walk + MathF.Cos( h ) * 0.25f * walk;
		bool isHgWep = Inventory?.ActiveDef?.IsFirearm ?? false;
		AddViewPunch4( new Angles( y2, x2, x2 * 50f ) * (0.0005f * (isHgWep ? 1.5f : 1f) * VisualEffectStrengthMul) );
		XMove = x;

		// 3. Strafe/inertia tilt (cl_camera.lua:194-204)
		angles += MovementInertiaAddView;
		float dt5 = Math.Clamp( Time.Delta * 5f, 0f, 1f );
		MovementInertiaAddView = new Angles(
			MathX.Lerp( MovementInertiaAddView.pitch, 0f, dt5 ),
			0f,
			MathX.Lerp( MovementInertiaAddView.roll, 0f, dt5 ) );
	}

	private void ApplyScreenShakes( ref ZCameraView view )
	{
		if ( _screenShakes.Count == 0 ) return;
		// Treat faked players as grounded so explosion/melee ground shakes are never dropped while ragdolled
		bool onGround = (Fake?.IsFaked ?? false) || (Controller.IsValid() && Controller.IsOnGround);
		for ( int i = _screenShakes.Count - 1; i >= 0; i-- )
		{
			var s = _screenShakes[i];
			float timeMul = (s.Created + s.Duration - Time.Now) / s.Duration;
			if ( timeMul <= 0f ) { _screenShakes.RemoveAt( i ); continue; }
			if ( !onGround && !s.AirShake ) continue;
			float distSqr = view.Origin.DistanceSquared( s.Pos );
			float mul = ZMath.InExpo( MathF.Max( 1f - distSqr / (s.Radius * s.Radius * 2f), 0f ) );
			if ( Time.Now >= s.NextRoll )
			{
				s.NextRoll = Time.Now + (100f - s.Frequency) / 100f;
				s.Normal = ZMath.VectorRand( -1f, 1f );
			}
			var vShake = s.Normal * (Game.Random.Float( 0f, 2f ) * timeMul) + ZMath.VectorRand( -0.2f, 0.2f );
			s.Final = ZMath.LerpVectorFT( 0.3f, s.Final, vShake );
			var outS = s.Final * (s.Amplitude / 5f * mul * timeMul * VisualEffectStrengthMul);
			outS.z *= 0.5f;
			outS.x = MathF.Max( outS.x, 0f );
			var r = view.RotationOverride ?? view.Angles.ToRotation();
			view.Origin += r.Forward * outS.x + r.Right * outS.y + r.Up * outS.z;
			if ( view.RotationOverride.HasValue )
			{
				var shaken = (r * new Angles( outS.z, 0f, outS.y ).ToRotation()).Normal;
				view.RotationOverride = shaken;
				view.Angles = shaken.Angles();
			}
			else
			{
				view.Angles.pitch += outS.z;
				view.Angles.roll += outS.y;
			}
			_screenShakes[i] = s;
		}
	}

	private void LogPreRenderError( string tag, Exception ex )
	{
		if ( Time.Now - _lastPreRenderErrTime >= 5f )
		{
			_lastPreRenderErrTime = Time.Now;
			Log.Warning( $"[Z-City] OnPreRender.{tag} error: {ex.Message}" );
		}
	}

	/// <summary>
	/// Called by ZAnimStageSystem at Stage.UpdateBones (order -10, strictly BEFORE SceneAnimationSystem).
	/// Computes breathing, base ValveBiped pose, weapon .zanim, and FABRIK TPIK SetBoneOverride poses safely.
	/// </summary>
	public void PreBonesUpdate()
	{
		if ( !BodyRenderer.IsValid() ) return;

		bool faked = Fake.IsValid() && Fake.IsFaked;
		bool hide = faked || !(Organism?.Alive ?? true);
		bool ragdollCombatPose = faked && ZConVars.RagdollCombat && (Organism?.Alive ?? false);
		bool goPro = IsLocalHuman && ZConVars.GoProMode && ZConVars.AllowGoPro && !faked;
		bool tp = IsLocalHuman && ZConVars.ThirdPerson && !faked;
		var org = Organism;

		// 1. Update exact Z-City breathing phase (cl_main.lua:700-778)
		try
		{
			if ( org.IsValid() )
			{
				float speed = Math.Clamp( org.Heartbeat / 60f, 1f, 3.3f ) * 0.5f * (org.O2 < 8f ? 0f : 1f);
				if ( org.Heartbeat > 1f && !org.HoldingBreath && org.LungsFunction && org.Alive && !org.HeadAmputated )
					_breathPhase += Math.Clamp( Time.Delta, 0f, 0.05f ) * 5.6f * speed;
				float sin = (MathF.Sin( _breathPhase ) + 1f) * 0.5f;
				if ( Retarget.IsValid() )
					Retarget.BreathScale = (org.Alive && !org.HeadAmputated) ? (1f + 0.05f * sin * MathF.Max( org.Pulse / 70f, 0.5f )) : 1f;

				// Exhale audio once per cycle when exerted (cl_main.lua:678-765, 450 HU audible cull)
				if ( !Application.IsDedicatedServer && sin < 0.1f && !_breathSfxFired && org.Alive && !org.HoldingBreath && org.LungsFunction && !org.HeadAmputated && org.Analgesia <= 1.5f )
				{
					_breathSfxFired = true;
					var breathPos = faked && Fake.IsValid() ? Fake.GetHeadTransform().Position : (WorldPosition + Vector3.Up * 56f);
					bool inRange = IsLocalHuman || !Scene.Camera.IsValid() || Scene.Camera.WorldPosition.DistanceSquared( breathPos ) <= 450f * 450f;
					float stamDef = 1f - Math.Clamp( org.Stamina / MathF.Max( org.StaminaMax, 1f ), 0f, 1f );
					float vol = MathF.Max( 0f, ZMath.Remap( org.Heartbeat, 70f, 300f, 0f, 0.25f ) ) + stamDef;
					if ( inRange && vol > 0.12f )
					{
						string prefix = IsFemaleModel ? "f" : "m";
						string path = $"mount://gmod/sound/snds_jack_hmcd_breathing/{prefix}{Game.Random.Int( 1, 4 )}.wav.vsnd";
						float classPitch = PlayerClass == ZPlayerClassId.Furry ? 0.20f : (PlayerClass == ZPlayerClassId.HeadcrabZombie ? -0.60f : 0f);
						float pitch = Math.Clamp( Math.Clamp( 1f + stamDef * 0.2f, 1f, 1.2f ) + classPitch + Game.Random.Float( -0.02f, 0.02f ), 0.35f, 1.6f );
						ZGModContent.TryPlayMountedSound( path, breathPos, Math.Clamp( vol, 0f, 1.0f ), pitch );
					}
				}
				else if ( sin >= 0.15f )
				{
					_breathSfxFired = false;
				}
			}
		}
		catch ( Exception ex ) { LogPreRenderError( "Breathing", ex ); }

		// 2. Push body animation flags into ZValveBipedRetarget & run base-pose pass
		try
		{
			if ( Retarget.IsValid() )
			{
				// Self-heal Driver/Target links if Stage.UpdateBones ran before OnStart or after hotload on a remote client
				if ( !Retarget.Driver.IsValid() && BodyRenderer.IsValid() ) Retarget.Driver = BodyRenderer;
				if ( !Retarget.Target.IsValid() && GModBodyRenderer.IsValid() ) Retarget.Target = GModBodyRenderer;

				var rawVel = (IsLocalHuman || (Networking.IsHost && IsBot)) ? GetVelocity() : SyncedVelocity;
				// Never feed Retarget.EffectiveVelocity back into Retarget.Velocity (breaks remote proxy walk-in-place latch!)
				Retarget.Velocity = rawVel;
				var animVel = IsLocalHuman ? rawVel : Retarget.EffectiveVelocity;
				float flatSq = animVel.WithZ( 0f ).LengthSquared;
				bool onGround = (IsLocalHuman && Controller.IsValid()) ? Controller.IsOnGround : SyncedOnGround;
				var activeDef = Inventory?.ActiveDef;
				var curEx = Weapons?.CurExact;
				bool isPistol = curEx?.IsPistol == true
					|| string.Equals( curEx?.HoldType, "pistol", StringComparison.OrdinalIgnoreCase )
					|| string.Equals( curEx?.HoldType, "revolver", StringComparison.OrdinalIgnoreCase )
					|| activeDef?.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;
				bool isFirearm = activeDef?.IsFirearm == true;
				bool isSprinting = IsSprintingInput && flatSq > 22500f && !IsCrouching && !faked;

				// Keep Retarget world-pose alive (with hidden render) while IsFaked && RagdollCombat so ragdoll tracks controller!
				Retarget.HideAll = hide && !ragdollCombatPose;
				Retarget.IsFirstPerson = (IsLocalHuman || ZSpectator.LocalFirstPersonTarget == this) && !hide && !tp && !goPro;
				Retarget.IsFemale = IsFemaleModel;
				Retarget.LeanAmount = IsLocalHuman ? _localLean : LeanAmount;
				Retarget.IsFirearm = isFirearm;
				Retarget.IsTwoHandedFirearm = isFirearm && !isPistol;
				bool sgReloading = Networking.IsHost
					? ((Weapons?.ShootgunReloadUntil ?? 0f) > Time.Now)
					: (Weapons?.SyncedShotgunReloading ?? false);
				Retarget.IsReloading = Weapons is { IsReloading: true } || sgReloading;
				bool crouchNow = (IsLocalHuman && !faked && Controller.IsValid()) ? Controller.IsDucking : IsCrouching;
				Retarget.IsCrouching = crouchNow;
				float duckDur = crouchNow ? 0.18f : 0.20f;
				_duckFraction = ZMath.Approach( _duckFraction, crouchNow ? 1f : 0f, Math.Clamp( Time.Delta, 0f, 0.05f ) / duckDur );
				Retarget.DuckFraction = DuckEased;
				Retarget.IsZombie = PlayerClass == ZPlayerClassId.HeadcrabZombie;
				Retarget.IsOnGround = onGround;
				Retarget.IsSwimming = (IsLocalHuman && Controller.IsValid()) ? Controller.IsSwimming : SyncedSwimming;
				Retarget.IsSprinting = isSprinting;
				Retarget.IsOnFire = org.IsValid() && org.IsOnFire;
				Retarget.IsMoving = flatSq > 900f && onGround;
				Retarget.HoldType = Weapons?.ComputeHoldType( this ) ?? "normal";
				Retarget.PlaybackRateMul = 1f;
				Retarget.LookAwayX = IsLocalHuman ? _lookX : SyncedLookX;
				Retarget.LookAwayY = IsLocalHuman ? _lookY : SyncedLookY;
				Retarget.EyeAngles = IsLocalHuman ? _eyeAngles : SyncedEyeAngles;
				bool predictedLocalAds = IsLocalHuman && isFirearm && !faked && !(org?.Otrub ?? false) && !AnyMenuOpen && Input.Down( "attack2" );
				Retarget.IsAiming = IsAiming || predictedLocalAds;
				Retarget.GoProMode = goPro;
				Retarget.AllViewPunch = IsLocalHuman ? AllViewPunch : Angles.Zero;
				Retarget.IsLocalViewer = IsLocalHuman;
				float ufDt = (Fake.IsValid() && Fake.UnfakeStartTime > 0f) ? (Time.Now - Fake.UnfakeStartTime) : -1f;
				if ( Fake.IsValid() && Fake.OldRagdollRenderer.IsValid() && ufDt >= 0f && ufDt < 1.0f )
				{
					Retarget.OldRagdollRenderer = Fake.OldRagdollRenderer;
					Retarget.UnfakeStartTime = Fake.UnfakeStartTime;
				}
				else
				{
					Retarget.OldRagdollRenderer = null;
				}
				if ( org.IsValid() )
				{
					Retarget.AmpHead = org.HeadAmputated;
					Retarget.AmpLArm = org.LArmAmputated;
					Retarget.AmpRArm = org.RArmAmputated;
					Retarget.AmpLLeg = org.LLegAmputated;
					Retarget.AmpRLeg = org.RLegAmputated;
					Retarget.LArmFracture = org.LArm;
					Retarget.Handcuffed = org.Handcuffed;
				}
			}

			if ( Retarget.IsValid() && HasGModBody )
				Retarget.PrepareBasePose();
		}
		catch ( Exception ex ) { LogPreRenderError( "BasePose", ex ); }

		// 3. Position unified world-space weapon & write weapon .zanim SetBoneOverride + push TPIK targets
		try { Weapons?.UpdateWeaponTransform( this ); }
		catch ( Exception ex ) { LogPreRenderError( "WeaponTransform", ex ); }

		// 4. Finalize FABRIK TPIK + live animated fingers + SmoothUnfake -> SetBoneOverride (atomically uploaded at Stage.UpdateBones(0))
		try
		{
			bool equipStateChanged = faked != _wasFakedEquip || hide != _wasHideEquip;
			_wasFakedEquip = faked;
			_wasHideEquip = hide;
			// On unfake/stand-up frame 0, restore BoneMergeTarget = GModBodyRenderer BEFORE FinalizeIkAndPush so standing BoneMerge overlays
			// receive fresh bone overrides immediately on frame 0 (zero 1-frame A-pose flash!)
			if ( !faked && equipStateChanged )
			{
				UpdateArmorProps();
				UpdateAccessories();
			}
			if ( Retarget.IsValid() && HasGModBody )
				Retarget.FinalizeIkAndPush();
			// Refresh holstered back/thigh weapons AFTER FinalizeIkAndPush so they track finalized SmoothUnfake/lean/breath poses with 0-frame lag (#449 #4)
			Weapons?.UpdateHolsteredWeapons( this );
			ZThrowableWeapon.UpdateAllLodgedFor( GameObject.Id );
			ZThrownMeleeProp.UpdateAllLodgedFor( GameObject.Id );
			// In RagdollCombat while faked, keep invisible standing GMod mesh from overlapping the live physics ragdoll
			if ( GModBodyRenderer.IsValid() && GModBodyRenderer.SceneModel is not null )
			{
				if ( ragdollCombatPose )
				{
					GModBodyRenderer.SceneModel.RenderingEnabled = false;
					GModBodyRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				}
				else if ( !hide )
				{
					GModBodyRenderer.SceneModel.RenderingEnabled = true;
					if ( !(Retarget?.HasFpShadowProxy ?? false) )
						GModBodyRenderer.RenderType = ModelRenderer.ShadowRenderType.On;
				}
			}
			// While faked (or on fake/hide transitions), push ragdoll head-shrink/TPIK & BoneMerge armor/accessory/tourniquet targets
			// here in Stage.UpdateBones (-10) BEFORE SceneAnimationSystem!
			if ( faked && Fake.IsValid() )
				Fake.ApplyVisualBoneOverrides();
			if ( faked || equipStateChanged )
			{
				UpdateArmorProps();
				UpdateAccessories();
				UpdateTourniquetsAndStumps();
			}
		}
		catch ( Exception ex ) { LogPreRenderError( "FinalizeIk", ex ); }
	}

	protected override void OnPreRender()
	{
		if ( !BodyRenderer.IsValid() ) return;

		if ( IsLocalHuman )
		{
			if ( GModBodyRenderer.IsValid() && !GModBodyRenderer.GameObject.Tags.Has( "localplayerbody" ) )
				GModBodyRenderer.GameObject.Tags.Add( "localplayerbody" );
			if ( BodyRenderer.IsValid() && !BodyRenderer.GameObject.Tags.Has( "localplayerbody" ) )
				BodyRenderer.GameObject.Tags.Add( "localplayerbody" );
			try { UpdateLocalCamera(); }
			catch ( Exception ex ) { LogPreRenderError( "LocalCamera", ex ); }
		}

		// Update PiP RT scope & holo lens uniforms AFTER UpdateLocalCamera so eye relief has zero 1-frame lag
		try { Weapons?.UpdateOptics( this ); }
		catch ( Exception ex ) { LogPreRenderError( "Optics", ex ); }

		// Align 3D armor, accessories, tourniquets, and gore stumps (reads fresh finalized bone transforms)
		try
		{
			UpdateArmorProps();
			UpdateAccessories();
			UpdateTourniquetsAndStumps();
		}
		catch ( Exception ex ) { LogPreRenderError( "Equipment", ex ); }
	}

	/// <summary>Live eyes attachment on FakeRagdoll (delegates to cached ZFakeRagdoll.GetEyesTransform, immune to 1P head shrink).</summary>
	private Transform GetFakeEyesTransform() => Fake.IsValid() ? Fake.GetEyesTransform() : GetEyeTransform();

	/// <summary>Exact cl_berserk.lua:127-131 70 BPM beat pulse shared between camera roll/FOV kick and post-process.</summary>
	private float ComputeBerserkBeat( ZOrganism org, float now, out float beatRaw, out float bi )
	{
		bi = Math.Clamp( org.Berserk, 0f, 3f ) * Math.Clamp( org.Consciousness, 0f, 1f );
		float elapsed = _berserkActiveStart >= 0f ? MathF.Max( 0f, now - _berserkActiveStart ) : 0f;
		beatRaw = 1f - ((elapsed - 0.85f) / 60f * 70f);
		float frac = ((beatRaw - MathF.Round( beatRaw )) % 1f + 1f) % 1f;
		return ZMath.InExpo( Math.Clamp( frac * 0.25f + 0.75f, 0f, 1f ) ) * bi * 2f;
	}

	private void UpdateLocalCamera()
	{
		var cam = Scene.Camera;
		if ( !cam.IsValid() ) return;

		var org = Organism;
		bool alive = org is { Alive: true };
		bool otrub = org is { Otrub: true };
		bool faked = Fake.IsValid() && Fake.IsFaked;
		if ( faked != _wasFakedCam )
		{
			_wasFakedCam = faked;
			_hasCamOld = false;
			AngleDiffLocalVec = Vector3.Zero;
			_deathLerp = 0f;
			if ( faked )
			{
				_fakeEnterTime = Time.Now;
				// Input may already have integrated this frame before rendering.
				if ( !_hasFakeCamRot )
				{
					_fakeCamRot = _eyeAngles.ToRotation().Normal;
					_hasFakeCamRot = true;
				}
				_camOldRot = _fakeCamRot;
			}
		}
		var vel = GetVelocity();

		// Global FOV adders (cl_camera.lua:331-333)
		float targetFovAdd = 0f;
		if ( IsSprintingInput && !faked && vel.LengthSquared > 1500f ) targetFovAdd += 10f;
		if ( org.IsValid() )
		{
			targetFovAdd -= (org.Immobilization / 8f) * VisualEffectStrengthMul;
			targetFovAdd += org.Adrenaline * 2.5f * VisualEffectStrengthMul;
			targetFovAdd += org.Noradrenaline * 7.5f * VisualEffectStrengthMul;
		}
		if ( Weapons is { IsSuiciding: true } )
		{
			float sElapsed = Math.Clamp( Weapons.SuicideElapsed, 0f, 8f );
			targetFovAdd -= (sElapsed / 8f) * 20f;
		}
		_lerpFovAdd = ZMath.LerpFT( 0.01f, _lerpFovAdd, targetFovAdd );
		if ( !alive || otrub ) _hgZoomToggle = false;
		bool zooming = alive && !otrub && !AnyMenuOpen && !RoundEndMenuOpen && !ZScoreboard.IsOpen && (_hgZoomToggle || ZKeybinds.Down( "Zoom" ));
		_lerpFovAdd2 = ZMath.LerpFT( 0.1f, _lerpFovAdd2, zooming ? -25f : 0f );

		float baseFov = Math.Clamp( ZConVars.Fov, 75f, 100f );
		// Subtle stamina exhaustion breathing FOV pulse (strictly 0 when Stamina >= 35%, attenuated while aiming)
		float exhaustFovPulse = (alive && !otrub && _ppExhaustLerp > 0.005f)
			? MathF.Sin( _exhaustBreathPhase ) * _ppExhaustLerp * (EffectiveAiming ? 0.35f : 1.15f) * VisualEffectStrengthMul
			: 0f;
		var view = new ZCameraView
		{
			Fov = baseFov + _lerpFovAdd + _lerpFovAdd2 + exhaustFovPulse,
			ZNear = 1f,
			ZFar = 16000f,
			DrawViewer = true
		};

		if ( faked )
		{
			UpdateCalcViewFake( ref view, baseFov );
		}
		else
		{
			var angles = _eyeAngles;
			var vpang = _vp2 + _vp3;

			// Berserk 70 BPM beat pitch/roll/FOV kick (cl_berserk.lua:195-203)
			if ( alive && org.BerserkActive )
			{
				float now = Time.Now;
				float beatInt = ComputeBerserkBeat( org, now, out float beatRaw, out float bi );
				float beatSign = (((beatRaw % 2f) + 2f) % 2f) > 1f ? 1f : -1f;
				angles.pitch -= beatInt * 0.2f * VisualEffectStrengthMul;
				angles.roll += (MathF.Cos( now * 0.3f ) * bi + beatInt * 2f * beatSign) * VisualEffectStrengthMul;
				view.Fov -= beatInt * 2f * VisualEffectStrengthMul;
			}

			var eyePos = GetHgEyePos( angles );

			// Velocity shake (cl_camera.lua:449-451)
			float velLen = vel.Length / 200f;
			if ( alive && !otrub )
			{
				if ( velLen > 0.01f )
					AddCameraPunch( ZMath.AngleRand( -1f, 1f ) * (velLen / 50f * VisualEffectStrengthMul) );
				if ( velLen > 2f )
					eyePos += ZMath.VectorRand( -1f, 1f ) * ((velLen - 2f) / 10f * VisualEffectStrengthMul);
			}

			UpdateCamThings( ref angles );

			if ( ZConVars.ThirdPerson )
			{
				// Tick weapon camera lerps in 3P so ADS/spray/adrenaline stay alive (cl_camera.lua:482)
				var scratchTp = view;
				scratchTp.Origin = eyePos;
				scratchTp.Angles = angles;
				Weapons?.ApplyWeaponCamera( this, eyePos, angles, ref scratchTp, velLen * 200f );
				// Exact cl_optics.lua:21-25: IsAimingNoScope returns true for ALL firearms aiming (including optics)
				bool aimingNoScope = EffectiveAiming && (Inventory?.ActiveDef?.IsFirearm ?? false);
				_thirdPersonAimLerp = ZMath.LerpFT( 0.1f, _thirdPersonAimLerp, aimingNoScope ? 0f : 1f );
				float lm1 = (_localLean < 0f ? _localLean * 2.2f : 0f) + 1f;
				float lm2 = (_localLean > 0f ? _localLean * 1.2f : 0f) + 1f;
				var r = angles.ToRotation();
				var tpOrigin = eyePos - r.Forward * (50f * _thirdPersonAimLerp) + r.Right * (18f * lm1 * lm2 * _thirdPersonAimLerp);
				var tr = Scene.Trace.Ray( eyePos, tpOrigin ).Radius( 4f ).IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
				view.Origin = tr.Hit ? tr.EndPosition : tpOrigin;
				view.Angles = angles;
				view.Fov = Math.Clamp( 50f + _lerpFovAdd + _lerpFovAdd2 + _thirdPersonAimLerp * 30f, 35f, 110f );
				view.ZNear = 0.7f;
			}
			else if ( ZConVars.GoProMode && ZConVars.AllowGoPro && alive )
			{
				// Tick weapon camera & HGAddView before GoPro override so recoil/shot/adrenaline lerps keep decaying (cl_camera.lua:519-555)
				var scratchView = view;
				scratchView.Origin = eyePos;
				scratchView.Angles = angles;
				Weapons?.ApplyWeaponCamera( this, eyePos, angles, ref scratchView, velLen * 200f );
				ApplyHGAddView( ref scratchView.Origin, ref scratchView.Angles );

				var headPos = eyePos;
				var headRot = angles.ToRotation();
				if ( Retarget.IsValid() && Retarget.TryGetEyesWorld( out var eyesTx ) && eyesTx.Position.DistanceSquared( eyePos ) < 400f )
				{
					headPos = eyesTx.Position;
					headRot = eyesTx.Rotation;
				}
				else if ( Retarget.IsValid() && Retarget.TryGetValveBoneWorld( "ValveBiped.Bip01_Head1", out var hTx ) )
				{
					headPos = hTx.Position;
					headRot = Rotation.LookAt( hTx.Rotation.Right, hTx.Rotation.Forward );
				}
				float gpX = Math.Clamp( ZConVars.GoProX, -10f, 10f );
				float gpY = Math.Clamp( ZConVars.GoProY, -10f, 10f );
				float gpZ = Math.Clamp( ZConVars.GoProZ, -10f, 10f );
				var gpPos = headPos + headRot.Up * (6f + gpZ) + headRot.Forward * (-3f + gpX) + headRot.Right * (6.5f + gpY);
				float nowGp = Time.Now;
				var vpGp = AllViewPunch;
				float wobPitch = MathF.Cos( nowGp ) * MathF.Sin( nowGp * 1.25f ) * 1.5f + vpGp.pitch * 0.35f;
				float wobYaw = MathF.Sin( nowGp * 2f ) * MathF.Cos( nowGp ) * 1.0f - vpGp.yaw * 0.35f;
				view.Origin = HullCheck( headPos, gpPos );
				view.Angles = (headRot * new Angles( 5f + wobPitch, 2f + wobYaw, 0f ).ToRotation()).Angles();
				view.Fov = 110f;
				view.ZNear = 0.7f;
			}
			else
			{
				view.Origin = eyePos;
				view.Angles = angles;

				// SWEP:Camera (ADS ZoomPos, settle wobble, mouse-turn shift, EyeSpray, FOV 80/60)
				bool handled = Weapons is not null && Weapons.ApplyWeaponCamera( this, eyePos, angles, ref view, velLen * 200f );
				if ( !handled && alive && !otrub )
				{
					// Default hands / non-firearm camera offset (weapon_hands_sh.lua:257) — clamped <= 4.5 HU so rapid 180° flicks never detach head!
					var flickOff = -(AngleDiffLocalVec * 150f) - (PosDiff * 0.5f);
					if ( flickOff.LengthSquared > 4.5f * 4.5f )
						flickOff = flickOff.Normal * 4.5f;
					view.Origin = eyePos + flickOff;
				}

				ApplyHGAddView( ref view.Origin, ref view.Angles );

				if ( GetCoolCameraBool() )
				{
					// Preserve EyeSpray / RealismCam / HGAddView inertia deltas & damped LeanCamMul roll instead of overwriting them!
					var wepInertiaDelta = ZMath.NormalizeAngles( view.Angles - angles );
					float dampedLeanRoll = _leanLerp * (10f - Math.Clamp( ZConVars.LeanCamMul, -10, 10 )) - AngleDiff.yaw * 0.5f;
					view.Angles = _realAngle + _vp1 * 0.4f + vpang + wepInertiaDelta;
					view.Angles.roll = dampedLeanRoll + wepInertiaDelta.roll + _vp1.roll * 0.4f + vpang.roll - ViewPunch4.roll;
				}

				// +altlook freelook rotation
				if ( MathF.Abs( _lookX ) > 0.001f || MathF.Abs( _lookY ) > 0.001f )
				{
					var r = view.Angles.ToRotation();
					r = Rotation.FromAxis( r.Up, -_lookX ) * r;
					r = Rotation.FromAxis( r.Right, -_lookY ) * r;
					view.Angles = r.Angles();
				}

				// Prevent 1P camera from sliding back into own neck stump or dipping into collar/chest during sprint/bob/flicks
				// while keeping ZNear = 1.0 and guaranteeing ZERO shift of exact ADS ZoomPos (adsBlend -> 1)!
				float adsBlend = Weapons?.AdsBlend ?? 0f;
				Transform headTx = default;
				bool hasHeadTx = HasGModBody && Retarget.IsValid() && Retarget.TryGetValveBoneWorld( "ValveBiped.Bip01_Head1", out headTx );
				Transform neckTx = default;
				bool hasNeckTx = !hasHeadTx && HasGModBody && Retarget.IsValid() && Retarget.TryGetValveBoneWorld( "ValveBiped.Bip01_Neck1", out neckTx );
				if ( (hasHeadTx || hasNeckTx) && adsBlend < 0.85f )
				{
					float hipWeight = 1f - adsBlend;
					var headAnchor = hasHeadTx ? headTx.Position : (neckTx.Position + Vector3.Up * 2.8f);
					var flatFwd = Rotation.FromYaw( angles.yaw ).Forward;
					var fromHead = view.Origin - headAnchor;
					if ( fromHead.LengthSquared < 144f )
					{
						float downFrac = Math.Clamp( ZMath.NormalizeAngle( angles.pitch ) / 85f, 0f, 1f );
						float minFwd = 2.6f + downFrac * 3.6f;
						float fwdClear = Vector3.Dot( fromHead, flatFwd );
						if ( fwdClear < minFwd )
							view.Origin += flatFwd * ((minFwd - fwdClear) * hipWeight);
						float minUp = 1.0f + (PlayerClass == ZPlayerClassId.Combine ? 4f : 0f);
						if ( !(Fake.IsValid() && Fake.IsGettingUp) && !(Controller?.IsSwimming ?? false) && fromHead.z < minUp )
							view.Origin += Vector3.Up * ((minUp - fromHead.z) * hipWeight);
					}
				}

				// HullCheck & subtract vp2+vp3 (during SmoothUnfake, anchor from rising Head1/Neck1 so cover shifts don't snag)
				float duckT = Application.IsDedicatedServer ? (IsCrouching ? 1f : 0f) : DuckEased;
		Vector3 rawEye = WorldPosition + Vector3.Up * MathX.Lerp( 64f, 38f, duckT );
				Vector3 hullStart = (Fake.IsValid() && Fake.IsGettingUp && (hasHeadTx || hasNeckTx))
					? (hasHeadTx ? headTx.Position : neckTx.Position)
					: (rawEye - Vector3.Up * 10f);
				view.Origin = HullCheck( hullStart, view.Origin );
				view.Angles -= vpang;
				view.Angles.roll += ViewPunch4.roll;
			}

			// SmoothUnfake camera blend: pure quaternion slerp from last fake rotation (even upside-down!) to standing view over 0.5s
			if ( Fake.IsValid() && Fake.IsGettingUp )
			{
				var curStandRot = view.Angles.ToRotation().Normal;
				if ( !_hasUnfakeDelta )
				{
					_unfakeStartDeltaRot = (curStandRot.Inverse * _fakeOldRot).Normal;
					_hasUnfakeDelta = true;
				}
				float k = ZMath.InOutSine( Math.Clamp( (Time.Now - Fake.UnfakeStartTime) / 0.5f, 0f, 1f ) );
				var rem = Rotation.Slerp( _unfakeStartDeltaRot, Rotation.Identity, k ).Normal;
				var blendedRot = (curStandRot * rem).Normal;
				view.RotationOverride = blendedRot;
				view.Angles = blendedRot.Angles();
			}
			else
			{
				_hasUnfakeDelta = false;
				_fakeOldAngles = view.Angles;
				_fakeOldRot = view.Angles.ToRotation().Normal;
			}
			_deathLerp = 0f;
			_hasDeathLocalAng = false;
		}

		var preShakeOrigin = view.Origin;
		ApplyScreenShakes( ref view );
		bool isAnyTp = ZConVars.ThirdPerson || (faked && (((ZConVars.ThirdPerson || ZConVars.RagdollCombat) && !ZConVars.FirstPersonRagdoll) || (!alive && !ZConVars.FirstPersonDeath)));
		if ( !isAnyTp && view.Origin.DistanceSquared( preShakeOrigin ) > 0.0001f )
			view.Origin = HullCheck( preShakeOrigin, view.Origin );

		// Exact Source 1 Hor+ FOV: GMod 4:3 horizontal FOV -> vertical FOV
		_currentFov = Math.Clamp( view.Fov, 40f, 130f );
		cam.WorldPosition = view.Origin;
		cam.WorldRotation = view.RotationOverride ?? view.Angles.ToRotation();
		cam.FovAxis = CameraComponent.Axis.Vertical;
		cam.FieldOfView = ZMath.GModFovToVertical( _currentFov );
		cam.ZNear = MathF.Max( view.ZNear, 0.7f );
		cam.ZFar = view.ZFar;
		// Synchronize 3D audio listener immediately with final camera pose (0-frame lag on mouse turns/leans/ADS)
		Sound.Listener = new Transform( cam.WorldPosition, cam.WorldRotation );

		ApplyPostProcessing( cam );
	}

	/// <summary>Clamps desired look angles cleanly within a spherical cone around the ragdoll head's forward axis without Euler gimbal snaps.</summary>
	private static Angles ClampAnglesToHeadCone( Angles wantAng, Rotation attRot, float maxConeDeg )
	{
		var wantRot = wantAng.ToRotation();
		var attFwd = attRot.Forward;
		var wantFwd = wantRot.Forward;
		float dot = Math.Clamp( Vector3.Dot( attFwd, wantFwd ), -1f, 1f );
		float angDeg = MathF.Acos( dot ) * (180f / MathF.PI);
		if ( angDeg <= maxConeDeg )
			return wantAng;

		var axis = Vector3.Cross( attFwd, wantFwd );
		var rotAxis = axis.LengthSquared > 1e-6f ? axis.Normal : (attRot.Up.LengthSquared > 1e-6f ? attRot.Up.Normal : Vector3.Up);
		var clampedFwd = (Rotation.FromAxis( rotAxis, maxConeDeg ) * attFwd).Normal;
		var upRef = MathF.Abs( Vector3.Dot( clampedFwd, wantRot.Up ) ) < 0.98f
			? wantRot.Up
			: (MathF.Abs( clampedFwd.z ) < 0.98f ? Vector3.Up : attRot.Up);
		return Rotation.LookAt( clampedFwd, upRef ).Angles();
	}

	private void UpdateCalcViewFake( ref ZCameraView view, float baseFov )
	{
		var org = Organism;
		bool alive = org is { Alive: true };
		bool otrub = org is { Otrub: true };
		var vpang = (_vp2 + _vp3).WithRoll( 0f );
		var eyesTx = GetFakeEyesTransform();
		var attRot = eyesTx.Rotation.Normal;
		var attAng = attRot.Angles();
		var eyeRot = _hasFakeCamRot ? _fakeCamRot : _eyeAngles.ToRotation().Normal;

		// Full unrestricted 360° 6-DOF conscious fake camera (zero head-cone wall so you can pitch endlessly up/upside-down/360°!)
		var angEyeRot = otrub ? attRot : eyeRot;

		// cshs_fake / deathlerp: lock to head physics only when CshsFake, unconscious, menus open, flying fast (>260 HU/s idle or >440 HU/s while aiming),
		// or during initial 0.35s fall-in tumble without active input. Honors BOTH Input.Down AND NetInput* / IsAiming!
		float fSpeed = Fake.GetPelvisVelocity().Length;
		bool activeControl = Input.Down( "Use" ) || NetInputUse
			|| Input.Down( "attack1" ) || NetInputAttack1
			|| Input.Down( "attack2" ) || NetInputAttack2
			|| IsAiming || ZWeaponController.DebugForceAds
			|| (Weapons.IsValid() && (Weapons.IsFakeWeaponInUse( this ) || Weapons.TimeSinceLastShot < 0.45f));
		bool settlingFall = (Time.Now - _fakeEnterTime) < 0.35f && !activeControl;
		bool fastLaunch = (!activeControl && fSpeed > 260f) || fSpeed > 440f;
		bool cshs = ZConVars.CshsFake || otrub || AnyMenuOpen || RoundEndMenuOpen || ZScoreboard.IsOpen
			|| fastLaunch || settlingFall;
		_deathLerp = ZMath.LerpFT( activeControl ? 0.35f : 0.16f, _deathLerp, (cshs && !(Fake?.IsGettingUp ?? false)) ? 1f : 0f );
		if ( _deathLerp > 0.001f )
			angEyeRot = Rotation.Slerp( angEyeRot, attRot, _deathLerp ).Normal;

		if ( org is { Alive: false } )
		{
			if ( ZConVars.FirstPersonDeath )
			{
				// Exact cl_fake.lua:335-336: 1P death follows live eyes attachment rotation as body tumbles
				angEyeRot = attRot;
			}
			else
			{
				if ( !_hasDeathLocalAng )
				{
					_deathLocalRot = (attRot.Inverse * eyeRot).Normal;
					_deathLocalAng = _deathLocalRot.Angles();
					_hasDeathLocalAng = true;
				}
				angEyeRot = (attRot * _deathLocalRot).Normal;
			}
		}
		else
		{
			_hasDeathLocalAng = false;
		}

		var pos = GetHgEyePos( attAng );
		var dummy = Angles.Zero;
		UpdateCamThings( ref dummy );

		// Exact cl_fake.lua:326, 346: FirstPersonRagdoll overrides BOTH ThirdPerson and RagdollCombat into 1P
		bool tpFake = ((ZConVars.ThirdPerson || ZConVars.RagdollCombat) && !ZConVars.FirstPersonRagdoll) || (org is { Alive: false } && !ZConVars.FirstPersonDeath);
		Rotation viewRot;
		if ( tpFake )
		{
			bool aimingNoScope = EffectiveAiming && (Inventory?.ActiveDef?.IsFirearm ?? false);
			_thirdPersonAimLerp = ZMath.LerpFT( 0.1f, _thirdPersonAimLerp, aimingNoScope ? 0f : 1f );
			var tpPos = pos - eyeRot.Forward * (60f * _thirdPersonAimLerp) + eyeRot.Right * (15f * _thirdPersonAimLerp);
			var tpReq = Scene.Trace.Ray( pos, tpPos ).Radius( 4f ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" );
			if ( Fake?.RagdollObject.IsValid() == true )
				tpReq = tpReq.IgnoreGameObjectHierarchy( Fake.RagdollObject );
			var tr = tpReq.Run();
			view.Origin = tr.Hit ? tr.EndPosition : tpPos;
			viewRot = eyeRot;
		}
		else if ( (ZConVars.RagdollCombat || ZConVars.ThirdPerson) && ZConVars.FirstPersonRagdoll && alive && !otrub )
		{
			// Exact cl_fake.lua:354-358: first-person RagdollCombat/ThirdPerson frees aim without holding Use
			view.Origin = pos;
			viewRot = eyeRot;
		}
		else
		{
			view.Origin = pos;
			viewRot = angEyeRot;
		}

		bool fpDead = !alive && ZConVars.FirstPersonDeath;
		if ( !fpDead )
			viewRot = (viewRot * new Angles( -vpang.pitch, -vpang.yaw, ViewPunch4.roll ).ToRotation()).Normal;
		if ( !fpDead && (MathF.Abs( _lookX ) > 0.001f || MathF.Abs( _lookY ) > 0.001f) )
		{
			viewRot = (Rotation.FromAxis( viewRot.Up, -_lookX ) * viewRot).Normal;
			viewRot = (Rotation.FromAxis( viewRot.Right, -_lookY ) * viewRot).Normal;
		}
		view.RotationOverride = viewRot;
		view.Angles = viewRot.Angles();
		view.Fov = baseFov + _lerpFovAdd + _lerpFovAdd2;
		view.ZNear = tpFake ? 0.7f : 1f;

		if ( alive )
		{
			Weapons?.ApplyWeaponCamera( this, view.Origin, view.Angles, ref view, 0f );
			viewRot = view.RotationOverride ?? view.Angles.ToRotation().Normal;
		}

		float adsBlendPost = alive ? (Weapons?.AdsBlend ?? 0f) : 0f;
		bool useFakeCool = GetCoolCameraBool() && !ZConVars.CshsFake && !tpFake && alive;
		if ( useFakeCool )
		{
			if ( adsBlendPost < 0.99f )
			{
				var coolBase = (eyeRot * new Angles( _vp1.pitch * 0.2f - vpang.pitch, _vp1.yaw * 0.2f - vpang.yaw, _vp1.roll * 0.2f ).ToRotation()).Normal;
				var coolTarget = _deathLerp > 0.001f
					? Rotation.Slerp( coolBase, angEyeRot, _deathLerp ).Normal
					: coolBase;
				if ( MathF.Abs( _lookX ) > 0.001f || MathF.Abs( _lookY ) > 0.001f )
				{
					coolTarget = (Rotation.FromAxis( coolTarget.Up, -_lookX ) * coolTarget).Normal;
					coolTarget = (Rotation.FromAxis( coolTarget.Right, -_lookY ) * coolTarget).Normal;
				}
				// Smoothly preserve exact ADS sight-aligned viewRot from ApplyWeaponCamera with zero 0.99 snap!
				viewRot = adsBlendPost > 0.001f
					? Rotation.Slerp( coolTarget, viewRot, adsBlendPost ).Normal
					: coolTarget;
			}
		}
		else if ( !fpDead )
		{
			var vpKick = _vp1 * (0.2f * (1f - adsBlendPost));
			if ( vpKick != Angles.Zero )
				viewRot = (viewRot * vpKick.ToRotation()).Normal;
		}

		if ( otrub || fpDead )
			viewRot = attRot;

		view.RotationOverride = viewRot;
		view.Angles = viewRot.Angles();

		// GoPro camera while faked (cl_fake.lua:404-406 — runs AFTER ApplyWeaponCamera so weapon lerps keep decaying!)
		if ( ZConVars.GoProMode && ZConVars.AllowGoPro && alive )
		{
			var headRot = eyesTx.Rotation;
			float gpX = Math.Clamp( ZConVars.GoProX, -10f, 10f );
			float gpY = Math.Clamp( ZConVars.GoProY, -10f, 10f );
			float gpZ = Math.Clamp( ZConVars.GoProZ, -10f, 10f );
			var gpPos = eyesTx.Position + headRot.Up * (6f + gpZ) + headRot.Forward * (-3f + gpX) + headRot.Right * (6.5f + gpY);
			float nowGp = Time.Now;
			var vpGp = AllViewPunch;
			float wobPitch = MathF.Cos( nowGp ) * MathF.Sin( nowGp * 1.25f ) * 1.5f + vpGp.pitch * 0.35f;
			float wobYaw = MathF.Sin( nowGp * 2f ) * MathF.Cos( nowGp ) * 1.0f - vpGp.yaw * 0.35f;
			view.Origin = HullCheck( eyesTx.Position, gpPos );
			var gpRot = (headRot * new Angles( 5f + wobPitch, 2f + wobYaw, 0f ).ToRotation()).Normal;
			view.RotationOverride = gpRot;
			view.Angles = gpRot.Angles();
			view.Fov = 110f;
			view.ZNear = 0.7f;
			_fakeOldAngles = view.Angles;
			_fakeOldRot = gpRot;
			return;
		}

		// 1P faked post-weapon collar clearance (strictly non-ADS: adsBlend < 0.05f so ADS sights never pop!) + live HullCheck
		if ( !tpFake )
		{
			bool hasFakeNeck = Fake.TryGetNeckBoneWorld( out var fNeckPost );
			if ( hasFakeNeck && adsBlendPost < 0.05f )
			{
				var pushDir = eyesTx.Rotation.Forward;
				// Avoid pushing straight down into asphalt when crawling face-down (eliminates floor-fight vertical jitter!)
				if ( pushDir.z > -0.55f )
				{
					var nr = fNeckPost.Rotation;
					var neckAnchor = fNeckPost.Position + nr.Forward * (3.8f + (PlayerClass == ZPlayerClassId.Combine ? 3.5f : 0f));
					var fromNeck = view.Origin - neckAnchor;
					float fwdClear = Vector3.Dot( fromNeck, pushDir );
					if ( fwdClear < 3.6f && fromNeck.LengthSquared < 81f )
						view.Origin += pushDir * ((3.6f - fwdClear) * (1f - adsBlendPost * 20f));
				}
			}
			view.Origin = HullCheck( hasFakeNeck ? fNeckPost.Position : eyesTx.Position, view.Origin );
		}

		_fakeOldAngles = view.Angles;
		_fakeOldRot = viewRot;
	}

	private void ApplyPostProcessing( CameraComponent cam )
	{
		var org = Organism;
		if ( !org.IsValid() ) return;

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.1f );
		float now = Time.Now;
		bool alive = org.Alive;
		bool otrub = alive && org.Otrub;
		bool nvg = alive && Armor?.NvgActive == true;
		bool goPro = alive && ZConVars.GoProMode && ZConVars.AllowGoPro;

		var vig = cam.GetComponent<Vignette>( true ) ?? cam.AddComponent<Vignette>();
		var ca = cam.GetComponent<ColorAdjustments>( true ) ?? cam.AddComponent<ColorAdjustments>();
		var chrom = cam.GetComponent<ChromaticAberration>( true ) ?? cam.AddComponent<ChromaticAberration>();
		var grain = cam.GetComponent<FilmGrain>( true ) ?? cam.AddComponent<FilmGrain>();
		var blur = cam.GetComponent<Blur>( true ) ?? cam.AddComponent<Blur>();
		var sharpen = cam.GetComponent<Sharpen>( true ) ?? cam.AddComponent<Sharpen>();
		var bloom = cam.GetComponent<Bloom>( true ) ?? cam.AddComponent<Bloom>();
		var tm = cam.GetComponent<Tonemapping>( true ) ?? cam.AddComponent<Tonemapping>();

		// TimeOfDay-aware ACES Auto-Exposure bounds (prevents +2x Night/DarkFog washout & bright BSP highlight clipping)
		var tod = ZGameManager.Current?.TimeOfDay ?? ZTimeOfDay.OvercastDay;
		tm.Enabled = true;
		tm.Mode = Tonemapping.TonemappingMode.ACES;
		tm.AutoExposureEnabled = true;
		switch ( tod )
		{
			case ZTimeOfDay.OvercastDay:
				tm.MinimumExposure = 0.55f;
				tm.MaximumExposure = 1.65f;
				tm.ExposureCompensation = 0.0f;
				tm.Rate = 2.0f;
				break;
			case ZTimeOfDay.Night:
				tm.MinimumExposure = 0.70f;
				tm.MaximumExposure = 1.25f;
				tm.ExposureCompensation = -0.15f;
				tm.Rate = 1.5f;
				break;
			case ZTimeOfDay.DarkFog:
				tm.MinimumExposure = 0.80f;
				tm.MaximumExposure = 1.05f;
				tm.ExposureCompensation = -0.25f;
				tm.Rate = 1.2f;
				break;
			case ZTimeOfDay.Sunrise:
			case ZTimeOfDay.Dusk:
			default:
				tm.MinimumExposure = 0.60f;
				tm.MaximumExposure = 1.55f;
				tm.ExposureCompensation = -0.05f;
				tm.Rate = 2.0f;
				break;
		}
		if ( nvg && (tod == ZTimeOfDay.Night || tod == ZTimeOfDay.DarkFog) )
			tm.MaximumExposure = MathF.Min( tm.MaximumExposure, 1.20f );

		// Underwater camera probe every 0.1s (cl_screeneffects.lua:124-168)
		if ( alive )
		{
			if ( now >= _nextWaterProbe )
			{
				_nextWaterProbe = now + 0.1f;
				var wTr = Scene.Trace.Sphere( 2f, cam.WorldPosition, cam.WorldPosition )
					.WithTag( "water" )
					.HitTriggersOnly()
					.Run();
				if ( wTr.Hit && !_isCamUnderwater )
					_waterDiveDarkUntil = now + 2.0f;
				_isCamUnderwater = wTr.Hit;
			}
			_waterLerp = ZMath.LerpFT( _isCamUnderwater ? 0.1f : 0.5f, _waterLerp, _isCamUnderwater ? 1f : 0f );
			if ( _waterLerp < 0.002f && !_isCamUnderwater ) _waterLerp = 0f;
			_waterBlurLerp = ZMath.LerpFT( _isCamUnderwater ? 0.1f : 0.01f, _waterBlurLerp, _isCamUnderwater ? 1f : 0f );
			if ( _waterBlurLerp < 0.002f && !_isCamUnderwater ) _waterBlurLerp = 0f;
		}
		else
		{
			_isCamUnderwater = false;
			_waterLerp = 0f;
			_waterBlurLerp = 0f;
			_waterDiveDarkUntil = 0f;
		}

		// Snap slow physiological PP lerps clean on death or instant Sandbox/round respawn so prior-life tunnel/cold/desat never lingers!
		if ( !alive || !_wasAliveCam )
		{
			_ppPainLerp = 0f;
			_ppShockLerp = 0f;
			_ppO2Lerp = 0f;
			_ppConsLerp = 1f;
			_ppTempLerp = 36.7f;
			_ppBloodSatLerp = 1f;
			_ppBloodLossLerp = 0f;
			_ppHypoxLerp = 0f;
			_ppAdrenLerp = 0f;
			_ppAssimLerp = 0f;
			_ppBurnLerp = 0f;
			_ppPepperLerp = 0f;
			_ppNauseaLerp = 0f;
			_ppExhaustLerp = 0f;
			_ppDisorientLerp = 0f;
			_hitFlashLerp = 0f;
			_prevPainAdd = 0f;
			_prevShock = 0f;
			_otrubFadeLerp = 0f;
			_otrubWakeUntil = 0f;
			_flashPeakWhite = 0f;
			_prevFlashBlind = 0f;
		}
		_wasAliveCam = alive;

		// Smooth 10 Hz organism vitals on client (cl_screeneffects.lua:392-419, cl_main.lua:441-531) — strictly 0 when healthy!
		// Responsive recovery (0.04..0.06) when trending back toward healthy so Admin Heal / medical recovery never feels stuck.
		float rawPainTarget = alive ? MathF.Max( org.Pain - 15f, 0f ) * (otrub ? 0.2f : 1f) : 0f;
		_ppPainLerp = ZMath.LerpFT( rawPainTarget < _ppPainLerp ? 0.06f : 0.05f, _ppPainLerp, rawPainTarget );
		if ( _ppPainLerp < 0.01f && rawPainTarget <= 0f ) _ppPainLerp = 0f;

		float rawCons = alive ? Math.Clamp( org.Consciousness, 0f, 1f ) : 1f;
		float shockTarget = alive
			? (org.Shock + (1f - rawCons) * 40f + (Weapons is { IsSuiciding: true } ? MathF.Max( 0f, org.Heartbeat - 90f ) : 0f))
			: 0f;
		_ppShockLerp = ZMath.LerpFT( shockTarget < _ppShockLerp ? 0.04f : 0.015f, _ppShockLerp, shockTarget );
		if ( _ppShockLerp < 0.01f && shockTarget <= 0f ) _ppShockLerp = 0f;

		// Exact cl_screeneffects.lua:392-395: O2 + CO + brain static snow accumulator (no desat!)
		float o2Deficit = alive ? MathF.Max( 0f, 30f - (org.O2 + org.CO) ) : 0f;
		if ( o2Deficit < 0.05f ) o2Deficit = 0f;
		float o2BrainTarget = alive
			? (o2Deficit * (otrub ? 2f : 10f) + (org.BrainNorm * 100f) * (otrub ? 1f : 5f))
			: 0f;
		_ppO2Lerp = ZMath.LerpFT( o2BrainTarget < _ppO2Lerp ? 0.04f : 0.015f, _ppO2Lerp, o2BrainTarget );
		if ( _ppO2Lerp < 0.05f && o2BrainTarget <= 0f ) _ppO2Lerp = 0f;

		// Hypoxia / choking / drowning / HeartStop rhythmic tunnel & darkening factor (strictly 0 when O2 >= 28, Pulse >= 68, !HeartStop)
		float o2Low = alive && org.O2 < 28f ? Math.Clamp( (28f - org.O2) / 20f, 0f, 1f ) : 0f;
		float pulseLow = alive && org.Pulse < 68f ? Math.Clamp( (68f - org.Pulse) / 68f, 0f, 1f ) * 0.45f : 0f;
		float hypoxTarget = alive ? Math.Clamp( o2Low + (org.HeartStop ? 0.65f : 0f) + pulseLow, 0f, 1f ) : 0f;
		_ppHypoxLerp = ZMath.LerpFT( hypoxTarget < _ppHypoxLerp ? 0.04f : 0.025f, _ppHypoxLerp, hypoxTarget );
		if ( _ppHypoxLerp < 0.002f && hypoxTarget <= 0f ) _ppHypoxLerp = 0f;

		// Blood loss darkening & tunnel vignette factor (Blood < 4200..2200 ml, strictly 0 when Blood >= 4200)
		float bloodLossTarget = alive && org.Blood < 4200f ? Math.Clamp( (4200f - org.Blood) / 2000f, 0f, 1f ) : 0f;
		_ppBloodLossLerp = ZMath.LerpFT( bloodLossTarget < _ppBloodLossLerp ? 0.04f : 0.02f, _ppBloodLossLerp, bloodLossTarget );
		if ( _ppBloodLossLerp < 0.002f && bloodLossTarget <= 0f ) _ppBloodLossLerp = 0f;

		// Exact cl_screeneffects.lua:416: instant consciousness drop (1.0), smooth recovery (0.03)
		_ppConsLerp = ZMath.LerpFT( rawCons < _ppConsLerp ? 1f : 0.03f, _ppConsLerp, rawCons );
		if ( MathF.Abs( 1f - _ppConsLerp ) < 0.002f && rawCons >= 0.999f ) _ppConsLerp = 1f;

		float tempTarget = alive ? org.Temperature : 36.7f;
		bool tempRecovering = MathF.Abs( tempTarget - 36.7f ) < MathF.Abs( _ppTempLerp - 36.7f );
		_ppTempLerp = ZMath.LerpFT( tempRecovering ? 0.04f : 0.015f, _ppTempLerp, tempTarget );
		if ( MathF.Abs( _ppTempLerp - 36.7f ) < 0.01f && MathF.Abs( tempTarget - 36.7f ) < 0.01f ) _ppTempLerp = 36.7f;

		// Opioids / Analgesia (therapeutic 0.15..1.2 warmth vs >1.2 overdose / Tranquilizer dreamy wave) + blood saturation
		float bloodNorm = alive && org.Blood < 4999f ? Math.Clamp( org.Blood / 5000f, 0f, 1f ) : 1f;
		float opioidWarm = alive ? Math.Clamp( (org.Analgesia - 0.15f) / 0.85f, 0f, 1f ) : 0f;
		float opioidTrip = alive ? Math.Clamp( MathF.Max( (org.Analgesia - 1.2f) / 1.5f, org.Tranquilizer ), 0f, 1f ) : 0f;
		float analgWave = opioidTrip > 0.01f ? MathF.Sin( now * 1.4f ) * opioidTrip * 0.42f : 0f;
		float bloodSatTarget = Math.Clamp( bloodNorm + opioidWarm * 0.10f + analgWave, 0.05f, 1.65f );
		_ppBloodSatLerp = MathX.Lerp( _ppBloodSatLerp, bloodSatTarget, Math.Clamp( dt * 20f, 0f, 1f ) );
		if ( MathF.Abs( _ppBloodSatLerp - 1f ) < 0.002f && MathF.Abs( bloodSatTarget - 1f ) < 0.001f ) _ppBloodSatLerp = 1f;

		// Exact cl_main.lua:441 adrenaline sharpen/contrast lerp at dt * 15 (no 0.2 deadzone)
		float adrenTarget = alive ? MathF.Min( org.Adrenaline, 1.5f ) : 0f;
		_ppAdrenLerp = MathX.Lerp( _ppAdrenLerp, adrenTarget, Math.Clamp( dt * 15f, 0f, 1f ) );
		if ( _ppAdrenLerp < 0.002f && adrenTarget <= 0f ) _ppAdrenLerp = 0f;

		// Assimilation / infection trip (cl_screeneffects.lua:419-453), active Burning, Pepper spray, Nausea/Vomit/HemotransfusionShock, Stamina exhaustion
		float assimTarget = alive ? Math.Clamp( org.Assimilated, 0f, 1f ) : 0f;
		_ppAssimLerp = ZMath.LerpFT( assimTarget < _ppAssimLerp ? 0.05f : 0.03f, _ppAssimLerp, assimTarget );
		if ( _ppAssimLerp < 0.002f && assimTarget <= 0f ) _ppAssimLerp = 0f;

		float burnRem = alive ? org.GetBurnRemaining() : 0f;
		float burnTarget = burnRem > 0f ? Math.Clamp( burnRem * 0.6f, 0.35f, 1f ) : 0f;
		_ppBurnLerp = ZMath.LerpFT( burnTarget > _ppBurnLerp ? 0.18f : 0.05f, _ppBurnLerp, burnTarget );
		if ( _ppBurnLerp < 0.002f && burnTarget <= 0f ) _ppBurnLerp = 0f;

		float pepperTarget = alive && org.IsSprayedAt ? 1f : 0f;
		_ppPepperLerp = ZMath.LerpFT( pepperTarget > _ppPepperLerp ? 0.15f : 0.035f, _ppPepperLerp, pepperTarget );
		if ( _ppPepperLerp < 0.002f && pepperTarget <= 0f ) _ppPepperLerp = 0f;

		float nauseaTarget = alive
			? Math.Clamp( (org.GetVomitRemaining() > 0f ? 0.85f : 0f) + (org.VomitInThroat ? 0.35f : 0f) + org.HemotransfusionShock * 0.9f, 0f, 1f )
			: 0f;
		_ppNauseaLerp = ZMath.LerpFT( nauseaTarget < _ppNauseaLerp ? 0.05f : 0.04f, _ppNauseaLerp, nauseaTarget );
		if ( _ppNauseaLerp < 0.002f && nauseaTarget <= 0f ) _ppNauseaLerp = 0f;

		float stamFrac = alive && org.StaminaMax > 1f ? Math.Clamp( org.Stamina / org.StaminaMax, 0f, 1f ) : 1f;
		float exhaustTarget = alive && stamFrac < 0.35f ? Math.Clamp( (0.35f - stamFrac) / 0.35f, 0f, 1f ) : 0f;
		_ppExhaustLerp = ZMath.LerpFT( exhaustTarget < _ppExhaustLerp ? 0.04f : 0.025f, _ppExhaustLerp, exhaustTarget );
		if ( _ppExhaustLerp < 0.002f && exhaustTarget <= 0f ) _ppExhaustLerp = 0f;

		bool taserActive = alive && org.GetTaserRemaining() > 0f;
		float taserPulse = taserActive ? (0.55f + 0.45f * MathF.Abs( MathF.Sin( now * 42f ) )) : 0f;

		// Berserk 3.95s Fury-13 windup & 70 BPM active beat (cl_berserk.lua:109-192)
		float berserkWindupElapsed = 0f;
		bool berserkWindup = alive && org.Berserk > 0.0001f && !org.BerserkActive;
		if ( berserkWindup )
		{
			if ( _berserkWindupStart < 0f ) _berserkWindupStart = now;
			berserkWindupElapsed = Math.Clamp( now - _berserkWindupStart, 0f, 3.95f );
		}
		else
		{
			_berserkWindupStart = -1f;
		}
		float berserkBeat = 0f;
		float berserkBi = 0f;
		bool berserkActive = alive && org.BerserkActive;
		if ( berserkActive )
			berserkBeat = ComputeBerserkBeat( org, now, out _, out berserkBi );

		// Noradrenaline pulsing visual intensity (cl_noradrenaline.lua:93-114)
		bool noradActive = alive && (org.NoradrenalineActive || org.Noradrenaline > 0.0001f);
		float noradStart = 0f;
		float noradClamped = 0f;
		float noradPulse = 0f;
		if ( noradActive )
		{
			if ( _noradStartTime < 0f ) _noradStartTime = now;
			noradClamped = Math.Clamp( org.Noradrenaline, 0f, 3f ) * rawCons;
			noradStart = Math.Clamp( (now - _noradStartTime) * 2f, 0f, 1f ) * MathF.Min( org.Noradrenaline, 3f );
			noradPulse = MathF.Sin( now * 10f ) * 0.25f;
		}
		else
		{
			_noradStartTime = -1f;
		}

		// Derived physiological channels (calibrated so mild shock/pain never pins solid black!)
		float painStrobe = ZMath.InOutSine( MathF.Abs( MathF.Cos( now * 2f ) ) ) * _ppPainLerp * 0.5f;
		float painEff = _ppPainLerp + painStrobe;
		bool painShockActive = _ppPainLerp > 0.001f || _ppShockLerp > 5f;
		float painShockVig = painShockActive
			? (Math.Clamp( painEff / 55f, 0f, 0.72f ) + Math.Clamp( MathF.Max( _ppShockLerp - 5f, 0f ) / 28f, 0f, 0.65f ))
			: 0f;
		float painGrain = painShockActive ? Math.Clamp( painEff / 90f, 0f, 0.75f ) : 0f;

		// Exact cl_utility.lua:374-394 suppression vignette (force/12), >7 desat (max(2-force/6, 0.4)), InBack blur
		float suppFrac = alive ? Math.Clamp( _suppression / 5f, 0f, 1f ) : 0f;
		float suppForce = alive ? MathF.Max( _suppression - 1f, 0f ) : 0f;
		float suppVig = suppForce > 0f ? Math.Clamp( suppForce / 12f, 0f, 0.75f ) : 0f;
		float suppSatMul = suppForce > 6f ? MathF.Max( 2f - suppForce / 6f, 0.4f ) : 1f;
		float suppBlur = (suppFrac > 0.1f && suppForce > 0f)
			? MathF.Max( 0f, MathF.Min( ZMath.InBack( suppFrac ), 0.85f ) ) * (suppForce / 10f) * 0.55f
			: 0f;

		float consLoss = Math.Clamp( 1f - _ppConsLerp, 0f, 1f );
		float o2Static = _ppO2Lerp > 1f ? Math.Clamp( _ppO2Lerp / 200f, 0f, 1f ) : 0f;
		float o2Vig = _ppO2Lerp > 1f ? Math.Clamp( _ppO2Lerp * (otrub ? 0.04f : 0.004f), 0f, 0.85f ) : 0f;
		float hypoxPulse = _ppHypoxLerp > 0.002f ? (0.85f + 0.15f * MathF.Sin( now * 2.4f )) : 0f;
		float hypoxVig = _ppHypoxLerp * 0.38f * hypoxPulse;
		float bloodVig = _ppBloodLossLerp > 0.002f ? _ppBloodLossLerp * 0.42f * (0.85f + 0.15f * MathF.Sin( now * 1.8f )) : 0f;
		float exhaustVig = _ppExhaustLerp > 0.002f ? _ppExhaustLerp * 0.16f * (0.85f + 0.15f * MathF.Sin( _exhaustBreathPhase )) : 0f;
		float k2 = alive ? (MathF.Max( 0f, (30f - org.O2) / 30f ) + consLoss) : 0f;
		if ( alive && 30f - org.O2 < 0.05f && consLoss <= 0f ) k2 = 0f;
		float k3 = alive && org.Blood < 4999f ? ((5000f / MathF.Max( org.Blood, 1000f )) - 1f) * 1.5f : 0f;
		// Exact cl_screeneffects.lua:475 cold curve: 34°C -> 29°C (/ 5f)
		float coldN = Math.Clamp( (34f - _ppTempLerp) / 5f, 0f, 1f );
		float heatN = Math.Clamp( (_ppTempLerp - 38f) / 4f, 0f, 1f );
		float fireHeat = MathF.Max( heatN, _ppBurnLerp );
		float nvgBlurNorm = Math.Clamp( _nvgBlurFade / 5f, 0f, 1f );

		// Continuous Flashbang dark-photobleach curve (no 0.8 discontinuous snap!)
		float flashDark = alive ? Math.Clamp( (FlashBlind - 0.05f) / 0.75f, 0f, 1f ) : 0f;

		// Vignette (cl_screeneffects.lua:495, cl_utility.lua:383, cl_berserk.lua:183, cl_noradrenaline.lua:105)
		float vigInt = painShockVig + _hitFlashLerp * 0.42f + o2Vig + hypoxVig + bloodVig + suppVig
			+ consLoss * 0.65f + coldN * 0.30f + heatN * 0.22f + _ppBurnLerp * 0.48f
			+ _ppPepperLerp * 0.45f + _ppAssimLerp * 0.45f + _ppNauseaLerp * 0.36f
			+ opioidTrip * 0.26f + exhaustVig + _waterLerp * 0.20f;
		if ( berserkActive ) vigInt = MathF.Max( vigInt, Math.Clamp( 0.55f * berserkBi, 0f, 0.85f ) );
		if ( noradActive ) vigInt += Math.Clamp( 0.35f * noradStart, 0f, 0.55f );
		if ( flashDark > 0.005f ) vigInt = MathF.Max( vigInt, flashDark * 0.95f );
		vigInt *= VisualEffectStrengthMul;
		// DM out-of-zone pulsing crimson edge warning
		bool dmOutOfZone = false;
		if ( alive && ZGameManager.Current is { IsValid: true, ModeId: ZGameModeId.DM, State: ZRoundState.Active, DmZoneActive: true } dmGm )
		{
			var bodyP = Fake?.IsFaked == true ? Fake.GetPelvisPosition() : WorldPosition;
			if ( bodyP.WithZ( 0 ).Distance( dmGm.ZoneCenter.WithZ( 0 ) ) > dmGm.ZoneRadius )
			{
				dmOutOfZone = true;
				vigInt = MathF.Max( vigInt, 0.48f + 0.14f * MathF.Sin( now * 6.5f ) );
			}
		}
		if ( _otrubFadeLerp > 0.005f ) vigInt = MathF.Max( vigInt, _otrubFadeLerp * 1.15f );
		vig.Enabled = vigInt > 0.005f;
		vig.Intensity = Math.Clamp( vigInt, 0f, 1f );
		vig.Smoothness = 0.65f;
		if ( dmOutOfZone )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.85f, 0.10f, 0.06f ), 0.78f );
		else if ( berserkActive )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.38f, 0.02f, 0.02f ), Math.Clamp( berserkBi * 0.45f, 0f, 0.75f ) );
		else if ( noradActive && noradStart > 0.15f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.04f, 0.16f, 0.36f ), Math.Clamp( noradStart * 0.45f, 0f, 0.7f ) );
		else if ( _ppBurnLerp > 0.08f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.78f, 0.18f, 0.02f ), Math.Clamp( _ppBurnLerp * 0.78f, 0f, 0.82f ) );
		else if ( _ppPepperLerp > 0.08f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.62f, 0.16f, 0.02f ), Math.Clamp( _ppPepperLerp * 0.75f, 0f, 0.78f ) );
		else if ( _ppAssimLerp > 0.08f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.48f, 0.06f, 0.46f ), Math.Clamp( _ppAssimLerp * 0.78f, 0f, 0.82f ) );
		else if ( _hitFlashLerp > 0.08f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.48f, 0.02f, 0.02f ), Math.Clamp( _hitFlashLerp * 0.65f, 0f, 0.65f ) );
		else if ( _ppNauseaLerp > 0.15f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.14f, 0.26f, 0.04f ), Math.Clamp( _ppNauseaLerp * 0.72f, 0f, 0.75f ) );
		else if ( _waterLerp > 0.2f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.02f, 0.14f, 0.26f ), _waterLerp * 0.7f );
		else if ( coldN > 0.25f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.08f, 0.22f, 0.36f ), coldN * 0.65f );
		else if ( heatN > 0.25f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.55f, 0.16f, 0.04f ), heatN * 0.65f );
		else if ( opioidTrip > 0.15f )
			vig.Color = Color.Lerp( Color.Black, new Color( 0.28f, 0.12f, 0.26f ), opioidTrip * 0.60f );
		else
			vig.Color = Color.Black;

		// Composed Color Adjustments (strictly sat=1, bright=1, contrast=1, hue=0 when healthy!)
		float sat = Math.Clamp(
			_ppBloodSatLerp
			* suppSatMul
			* (1f - coldN * 0.32f)
			* (1f - _ppNauseaLerp * 0.22f)
			* (1f + _ppAdrenLerp * 0.07f)
			* (1f + _ppAssimLerp * 0.22f),
			0.05f, 2.0f );
		float bright = Math.Clamp(
			1f - consLoss * 0.50f - _ppBloodLossLerp * 0.28f - _ppHypoxLerp * 0.34f * hypoxPulse
			+ (taserActive ? taserPulse * 0.28f : 0f),
			0.02f, 2.2f );
		// Calibrated for s&box linear-HDR ColorAdjustments (keeps shadows readable instead of crushing mid-tones to pure black)
		float contrast = Math.Clamp(
			1f + Math.Clamp( painEff / 90f, 0f, 1f ) * 0.16f
			+ _hitFlashLerp * 0.12f
			+ _ppAdrenLerp * 0.05f
			+ fireHeat * 0.10f
			- opioidWarm * 0.05f,
			0.5f, 1.35f );
		float hue = (coldN > 0.05f ? coldN * 14f : 0f)
			- (fireHeat > 0.05f ? fireHeat * 14f : 0f)
			- opioidWarm * 6f
			- (opioidTrip > 0.02f ? opioidTrip * 8f * MathF.Cos( now * 0.9f ) : 0f)
			+ (_ppAssimLerp > 0.02f ? _ppAssimLerp * 26f * MathF.Sin( now * 1.6f ) : 0f)
			+ (_ppNauseaLerp > 0.02f ? _ppNauseaLerp * 16f : 0f)
			- (_ppPepperLerp > 0.02f ? _ppPepperLerp * 10f : 0f);

		if ( berserkWindup )
		{
			float wt = Math.Clamp( berserkWindupElapsed / 3.95f, 0f, 1f );
			contrast = MathX.Lerp( contrast, 1.0f + wt * 0.38f, Math.Clamp( berserkWindupElapsed * 2f, 0f, 1f ) );
			bright = Math.Clamp( bright + wt * 0.22f, 0.02f, 2.2f );
			hue -= wt * 14f;
		}
		else if ( berserkActive )
		{
			// Exact cl_berserk.lua:137: active berserk DESATURATES on 70 BPM beats (down to 0.1x) + crimson shift
			sat *= (1f - Math.Clamp( berserkBeat, 0f, 0.9f ));
			contrast = Math.Clamp( contrast * (1f + Math.Clamp( berserkBeat * 0.06f, 0f, 0.22f )), 0.5f, 1.42f );
			hue -= 18f;
		}
		else if ( noradActive )
		{
			contrast = Math.Clamp( contrast * (1f + Math.Clamp( 0.10f * noradStart, 0f, 0.18f )), 0.5f, 1.38f );
			hue += Math.Clamp( 22f * noradStart, 0f, 28f );
		}

		// Underwater dive darkening & tint (cl_screeneffects.lua:120-166)
		float waterDive = _waterDiveDarkUntil > now ? Math.Clamp( (_waterDiveDarkUntil - now) * 0.5f, 0f, 1f ) : 0f;
		if ( waterDive > 0.005f )
			bright = Math.Clamp( bright - 0.5f * waterDive, 0.02f, 2.2f );
		if ( _waterLerp > 0.005f )
			hue += _waterLerp * 18f;

		// Flashbang blinding white-out peak (_flashPeakWhite -> 0 over ~0.65s) smoothly decaying through continuous photobleached darkness (cl_screeneffects.lua:717-755)
		if ( flashDark > 0.005f )
			bright = MathX.Lerp( bright, 0.12f, flashDark );
		if ( alive && _flashPeakWhite > 0.01f )
		{
			bright = MathX.Lerp( bright, 2.2f, _flashPeakWhite );
			sat = MathX.Lerp( sat, 0.05f, _flashPeakWhite );
		}

		// Halve all status/environment/flash color-grading deviations from neutral before applying NVG & Otrub blackout
		sat = 1f + (sat - 1f) * VisualEffectStrengthMul;
		bright = 1f + (bright - 1f) * VisualEffectStrengthMul;
		contrast = 1f + (contrast - 1f) * VisualEffectStrengthMul;
		hue *= VisualEffectStrengthMul;

		if ( nvg )
		{
			// Exact sh_armorstuff.lua:600-622: monochrome cyan-white phosphor (colour=0), softened 1.45x brightness for Night/DarkFog
			sat = 0f;
			bright = Math.Clamp( bright * 1.45f, 0.02f, 2.2f );
			contrast = Math.Clamp( contrast * 1.12f, 0.5f, 1.38f );
			hue = 8f;
		}

		// NVG toggle focus blackout fade (sh_equiprender.lua:297-303, 368-378)
		if ( nvgBlurNorm > 0.005f )
			bright = Math.Clamp( bright * (1f - nvgBlurNorm * 0.90f), 0.02f, 2.2f );

		// Smooth Otrub blackout (0.35s fade-out -> 0.02f near-black) & wake-up (0.5s hold + 2.0s InOutSine fade-in)
		if ( _otrubFadeLerp > 0.005f )
		{
			sat *= MathX.Lerp( 1f, 0.10f, _otrubFadeLerp );
			bright = MathX.Lerp( bright, 0.02f, _otrubFadeLerp );
		}

		bool caActive = MathF.Abs( sat - 1f ) > 0.005f || MathF.Abs( bright - 1f ) > 0.005f || MathF.Abs( contrast - 1f ) > 0.005f || MathF.Abs( hue ) > 0.1f;
		ca.Enabled = caActive;
		ca.Blend = caActive ? 1f : 0f;
		ca.Saturation = sat;
		ca.Brightness = bright;
		ca.Contrast = contrast;
		ca.HueRotate = hue;

		// Chromatic aberration: pain > 10 + brain (cl_main.lua:485-494), hit flash, _ppDisorientLerp > 1, opioids, assimilation, burn, pepper, taser, flash, Berserk windup
		float newPain = alive ? MathF.Max( org.Pain - 10f, 0f ) : 0f;
		float painBrainAberr = (newPain > 0f || (alive && org.BrainNorm > 0.001f))
			? MathF.Max( newPain / 30f + (alive ? org.BrainNorm * 10f : 0f), 0f ) / 30f
			: 0f;
		float disOver = (alive && _ppDisorientLerp > 1f && PlayerClass != ZPlayerClassId.HeadcrabZombie) ? (_ppDisorientLerp - 1f) : 0f;
		float berserkWindupCa = berserkWindup ? MathF.Max( 0f, 3.5f - berserkWindupElapsed ) * 0.18f : 0f;
		float chromAmt = Math.Clamp(
			painBrainAberr * 0.85f
			+ _hitFlashLerp * 0.16f
			+ disOver * 0.06f
			+ opioidTrip * (0.20f + 0.12f * MathF.Abs( MathF.Sin( now * 1.4f ) ))
			+ _ppAssimLerp * (0.22f + 0.14f * MathF.Abs( MathF.Sin( now * 2.5f ) ))
			+ _ppBurnLerp * 0.16f
			+ _ppPepperLerp * 0.18f
			+ taserPulse * 0.28f
			+ FlashBlind * 0.25f
			+ berserkWindupCa,
			0f, 0.70f ) * VisualEffectStrengthMul;
		chrom.Enabled = chromAmt > 0.005f;
		if ( chrom.Enabled )
		{
			chrom.Scale = chromAmt;
			chrom.Offset = new Vector3( 6f, 2f, 4f );
		}

		// Film grain: pain (cl_screeneffects.lua:505), O2+CO+brain snow (L622-635), consciousness, NVG, Berserk/Noradrenaline, fear
		float statusGrain = Math.Clamp(
			painGrain * 0.55f
			+ o2Static * 0.45f
			+ consLoss * 0.22f
			+ (berserkActive ? Math.Clamp( 0.2f * berserkBi, 0f, 0.35f ) : 0f)
			+ (noradActive ? Math.Clamp( 0.2f * noradClamped * noradStart, 0f, 0.35f ) : 0f)
			+ (alive ? MathF.Max( 0f, org.Fear - 0.1f ) * 0.06f : 0f),
			0f, 0.65f ) * VisualEffectStrengthMul;
		float grainAmt = Math.Clamp( statusGrain + (nvg ? 0.07f : 0f), 0f, 0.65f );
		grain.Enabled = grainAmt > 0.005f;
		grain.Intensity = grainAmt;

		// Local-only NVG white-phosphor illuminator (sh_armorstuff.lua:717-719) OR flashbang close-up silhouette light (cl_screeneffects.lua:731-732)
		var nvgSpot = cam.GameObject.GetComponent<SpotLight>( true );
		bool showNvgLight = nvg && alive && !otrub && FlashBlind < 0.75f;
		bool showFlashBlindLight = FlashBlind >= 0.75f && alive && !otrub;
		if ( showNvgLight )
		{
			nvgSpot ??= cam.GameObject.AddComponent<SpotLight>();
			nvgSpot.Enabled = true;
			nvgSpot.Radius = Math.Clamp( 500000f / MathF.Max( _currentFov, 40f ), 3000f, 6000f );
			nvgSpot.ConeOuter = Math.Clamp( _currentFov + 45f, 100f, 135f );
			nvgSpot.ConeInner = Math.Clamp( _currentFov + 15f, 65f, 105f );
			nvgSpot.Attenuation = 0.35f;
			nvgSpot.Shadows = false;
			nvgSpot.LightColor = new Color( 0.68f, 1.0f, 0.96f ) * 3.0f;
		}
		else if ( showFlashBlindLight )
		{
			nvgSpot ??= cam.GameObject.AddComponent<SpotLight>();
			nvgSpot.Enabled = true;
			nvgSpot.Radius = 40f;
			nvgSpot.ConeInner = 110f;
			nvgSpot.ConeOuter = 160f;
			nvgSpot.Attenuation = 0.6f;
			nvgSpot.Shadows = false;
			nvgSpot.LightColor = new Color( 1f, 0.98f, 0.94f ) * 1.4f;
		}
		else if ( nvgSpot.IsValid() )
		{
			nvgSpot.Enabled = false;
		}

		// Blur: _ppDisorientLerp > 1, blood k3 (cl_main.lua:443,500), O2/cons k2, high pain, hit flash, otrub eyelid transition, brain, suppression, heat/burn, opioids, pepper, nausea, taser, flash, shot pulse, NVG, Berserk/Norad, underwater (strictly 0 when healthy!)
		float shotBlur = alive ? Math.Clamp( (Weapons?.WeaponShotBlurPulse ?? 0f) * 3.5f, 0f, 0.14f ) : 0f;
		float painBlur = Math.Clamp( (painEff - 15f) / 85f, 0f, 0.22f );
		float otrubTransitionBlur = _otrubFadeLerp * (1f - _otrubFadeLerp) * 0.90f;
		float statusBlur = (
			disOver * 0.08f
			+ (alive ? org.BrainNorm * 0.45f : 0f)
			+ Math.Clamp( k3 * 0.14f, 0f, 0.35f )
			+ Math.Clamp( k2 * 0.22f, 0f, 0.35f )
			+ painBlur
			+ _hitFlashLerp * 0.14f
			+ heatN * 0.14f
			+ _ppBurnLerp * 0.18f
			+ _ppPepperLerp * 0.38f
			+ _ppNauseaLerp * 0.16f
			+ taserPulse * 0.16f
			+ suppBlur
			+ shotBlur
			+ opioidWarm * 0.06f
			+ opioidTrip * 0.28f
			+ FlashBlind * 0.55f
			+ (berserkActive ? Math.Clamp( 0.12f * berserkBi, 0f, 0.20f ) : 0f)
			+ (noradActive ? MathF.Max( 0f, 0.20f * MathF.Abs( noradPulse ) * noradStart ) : 0f)
			+ _waterBlurLerp * 0.22f) * VisualEffectStrengthMul;
		float blurAmt = Math.Clamp(
			statusBlur
			+ otrubTransitionBlur
			+ (nvg ? 0.08f : 0f)
			+ nvgBlurNorm * 0.65f,
			0f, 0.80f );
		blur.Size = blurAmt;
		blur.Enabled = blurAmt > 0.005f;

		// Sharpen (exact cl_main.lua:441-445 adrenaline dt*15 lerp from >0, noradrenaline, GoPro — neutral 0 when healthy)
		float sharpAmt = Math.Clamp( _ppAdrenLerp * 0.42f + (noradActive ? 0.35f : 0f) + (goPro ? 0.22f : 0f), 0f, 1.0f ) * VisualEffectStrengthMul;
		sharpen.Enabled = sharpAmt > 0.005f;
		sharpen.Scale = sharpAmt;

		// Bloom (strictly OFF when healthy — active only for Flashbang white-out peak, GoPro, NVG, Berserk/windup, active Burning, Assimilation glow, or Underwater)
		bool flashWhiteBloom = alive && _flashPeakWhite > 0.01f;
		bool wantBloom = flashWhiteBloom || goPro || nvg || berserkActive || (berserkWindup && berserkWindupElapsed > 0.15f)
			|| _ppBurnLerp > 0.12f || _ppAssimLerp > 0.15f || _waterLerp > 0.05f;
		bloom.Enabled = wantBloom;
		if ( wantBloom )
		{
			if ( flashWhiteBloom )
			{
				bloom.Threshold = 0.08f;
				bloom.Strength = Math.Clamp( _flashPeakWhite * 1.65f, 0.05f, 1.65f ) * VisualEffectStrengthMul;
				bloom.Tint = Color.White;
			}
			else if ( berserkWindup )
			{
				bloom.Threshold = 0.65f;
				bloom.Strength = Math.Clamp( berserkWindupElapsed * 0.45f, 0.05f, 1.6f ) * VisualEffectStrengthMul;
				bloom.Tint = new Color( 1.0f, 0.25f, 0.25f );
			}
			else if ( berserkActive )
			{
				bloom.Threshold = 0.65f;
				bloom.Strength = Math.Clamp( berserkBeat * 0.35f, 0.15f, 1.4f ) * VisualEffectStrengthMul;
				bloom.Tint = new Color( 1.0f, 0.22f, 0.22f );
			}
			else if ( _ppBurnLerp > 0.12f )
			{
				bloom.Threshold = 0.55f;
				bloom.Strength = Math.Clamp( _ppBurnLerp * 0.72f, 0.10f, 0.75f ) * VisualEffectStrengthMul;
				bloom.Tint = new Color( 1.0f, 0.42f, 0.12f );
			}
			else if ( _ppAssimLerp > 0.15f )
			{
				bloom.Threshold = 0.60f;
				bloom.Strength = Math.Clamp( _ppAssimLerp * 0.55f, 0.08f, 0.58f ) * VisualEffectStrengthMul;
				bloom.Tint = new Color( 0.92f, 0.35f, 0.90f );
			}
			else if ( nvg )
			{
				bloom.Threshold = 0.40f;
				bloom.Strength = 0.42f;
				bloom.Tint = new Color( 0.85f, 1.0f, 0.98f );
			}
			else if ( goPro )
			{
				bloom.Threshold = 0.80f;
				bloom.Strength = 0.45f * VisualEffectStrengthMul;
				bloom.Tint = Color.White;
			}
			else
			{
				bloom.Threshold = 0.35f;
				bloom.Strength = Math.Clamp( _waterLerp * 0.45f, 0f, 0.45f ) * VisualEffectStrengthMul;
				bloom.Tint = new Color( 0.15f, 0.65f, 1.0f );
			}
		}
	}
}

namespace ZCity;

public sealed partial class ZWeaponController
{
	public bool HasPinnedCarry => SyncedHasPinnedCarry || (_grabPinned && _grabbedBody.IsValid());
	public bool HasLivePiPScope { get; private set; }
	public bool HasLiveHoloLens { get; private set; }
	public bool IsUsingOptic
	{
		get
		{
			string oId = Player?.Inventory?.ActiveOpticId ?? "";
			if ( !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out var ex ) )
				return ex.IsOptic;
			string wId = Player?.Inventory?.ActiveWeaponId ?? "";
			if ( !string.IsNullOrEmpty( wId ) && BuiltinScopeSpecs.ContainsKey( wId ) )
				return true;
			return (Player?.Inventory?.ActiveItem?.HasOptic ?? false) || (Player?.Inventory?.ActiveDef?.HasOptic ?? false);
		}
	}
	public bool HasDualBackupSight
	{
		get
		{
			string oId = Player?.Inventory?.ActiveOpticId ?? "";
			return !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out var ex ) && ex.DualSightUpOffset > 0.01f;
		}
	}
	public bool HasVariableOptic => _opticFovMax > _opticFovMin + 0.5f;
	public bool UsingBackupSight { get; private set; }
	public float CurrentOpticFov { get; private set; } = 12f;
	/// <summary>Exact homigrad_base/cl_camera.lua:125-134 SWEP:Blur motion-blur shot pulse.</summary>
	public float WeaponShotBlurPulse
	{
		get
		{
			var def = Player?.Inventory?.ActiveDef;
			if ( def is not { IsFirearm: true } ) return 0f;
			float weight = _rigExact?.Weight > 0.05f ? _rigExact.Weight : MathF.Max( def.Weight, 0.5f );
			float span = 0.01f * (MathF.Max( weight - 1f, 0.1f ) * 5f + 1f);
			return GetAnimPosShoot2( _lastShootRealTime, span ) * 0.03f;
		}
	}
	public float SuicideStartTime { get; private set; }
	public float SuicideElapsed => IsSuiciding && SuicideStartTime > 0f ? MathF.Max( 0f, Time.Now - SuicideStartTime ) : 0f;

	private float _opticFovMin = 12f;
	private float _opticFovMax = 12f;
	private float _fovModeLerp;
	private float _fovShotLerp;
	private float _shotPulse;
	private float _shot2Pulse;
	private Angles _eyeSpray;
	private Angles _eyeSprayVel;
	private Angles _sprayAngles;
	private Vector3 _scopedLerpAddVec;
	private Vector3 _randomPos;
	private Vector3 _randomPosL;
	private float _nextRandomPosTime;
	private float _lastZoomStart;
	private bool _wasZooming;
	private float _adsK;
	private float _buttstockAttackTime = -10f;
	private float _deployStartTime = -10f;
	private float _handsWalkLerp;
	private float _handsHuyTime;
	private float _nextPostureChangeTime;
	private Angles _lerpedAdren;
	private Vector3 _lastAppliedAdsOffset;
	private float _lastAppliedFovDelta;
	private Vector3 _switchCamOffset;
	private float _switchCamFovDelta;

	public void CaptureCameraSwitchBlend()
	{
		float len = _lastAppliedAdsOffset.Length;
		_switchCamOffset = len > 18f ? _lastAppliedAdsOffset * (18f / len) : _lastAppliedAdsOffset;
		_switchCamFovDelta = Math.Clamp( _lastAppliedFovDelta, -35f, 15f );
		_lastAppliedAdsOffset = Vector3.Zero;
		_lastAppliedFovDelta = 0f;
	}

	public float GetCarriedMass() => _grabbedBody.IsValid() ? _grabbedBody.Mass : 0f;

	public bool TryGetCarryTether( out Vector3 pos )
	{
		if ( _grabbedBody.IsValid() ) { pos = _grabbedBody.WorldPosition; return true; }
		pos = Vector3.Zero;
		return false;
	}

	public float GetVisualWeight()
	{
		if ( _rigExact is not null )
		{
			if ( _rigExact.VisualWeight > 0f ) return _rigExact.VisualWeight;
			if ( _rigExact.Weight > 0f ) return _rigExact.Weight;
		}
		return Player?.Inventory?.ActiveDef?.Weight ?? 0f;
	}

	public void AdjustOpticZoom( float delta )
	{
		if ( !HasVariableOptic ) return;
		CurrentOpticFov = Math.Clamp( CurrentOpticFov + delta, _opticFovMin, _opticFovMax );
	}

	/// <summary>Proportional scroll-wheel zoom steps + subtle mechanical click (cl_optics.lua:12,273).</summary>
	public void AdjustOpticZoomSteps( float notches )
	{
		if ( !HasVariableOptic || MathF.Abs( notches ) < 0.01f ) return;
		float step = Math.Clamp( (_opticFovMax - _opticFovMin) * 0.14f, 0.8f, 3.0f );
		float prev = CurrentOpticFov;
		CurrentOpticFov = Math.Clamp( CurrentOpticFov - notches * step, _opticFovMin, _opticFovMax );
		if ( MathF.Abs( CurrentOpticFov - prev ) > 0.01f )
		{
			float t = (_opticFovMax - CurrentOpticFov) / MathF.Max( _opticFovMax - _opticFovMin, 0.1f );
			ZMath.PlaySound2D( ZSounds.SafetyClick, 0.14f, 0.90f + t * 0.25f );
		}
	}

	public void ToggleBackupSight()
	{
		var ply = Player;
		if ( !ply.IsValid() ) return;
		string oId = ply.Inventory?.ActiveOpticId ?? "";
		if ( !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out var ex ) && ex.DualSightUpOffset > 0.01f )
		{
			UsingBackupSight = !UsingBackupSight;
			string snd = UsingBackupSight
				? $"weapons/universal/uni_ads_in_0{Game.Random.Int( 1, 6 )}.wav"
				: "weapons/universal/uni_ads_out_01.wav";
			PlayRawSourceSound( snd, ply.GetEyeTransform().Position, 0.35f, Game.Random.Float( 0.95f, 1.05f ) );
		}
	}

	public void RefreshOpticFovBounds()
	{
		UsingBackupSight = false;
		string oId = Player?.Inventory?.ActiveOpticId ?? "";
		string wId = Player?.Inventory?.ActiveWeaponId ?? "";
		if ( !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out var ex ) && ex.IsOptic )
		{
			_opticFovMin = ex.FovMin > 0.5f ? ex.FovMin : 3.5f;
			_opticFovMax = ex.FovMax >= _opticFovMin ? ex.FovMax : _opticFovMin;
			CurrentOpticFov = _opticFovMax;
		}
		else if ( string.IsNullOrEmpty( oId ) && BuiltinScopeSpecs.TryGetValue( wId, out var bSpec ) )
		{
			_opticFovMin = bSpec.FovMin > 0.5f ? bSpec.FovMin : 6f;
			_opticFovMax = bSpec.FovMax >= _opticFovMin ? bSpec.FovMax : _opticFovMin;
			CurrentOpticFov = _opticFovMax;
		}
		else
		{
			_opticFovMin = _opticFovMax = CurrentOpticFov = 12f;
		}
		_displayOpticFov = CurrentOpticFov;
	}

	public void HostChangePosture( int posture )
	{
		var ply = Player;
		if ( !Networking.IsHost || !ply.IsValid() ) return;
		if ( Time.Now < _nextPostureChangeTime ) return;
		_nextPostureChangeTime = Time.Now + 0.1f;

		var def = ply.Inventory?.ActiveDef;
		bool pistol = IsPistolHold( def, _rigExact );
		bool rArmAmp = ply.Organism?.RArmAmputated == true;
		int prev = ply.WeaponPosture;
		if ( posture >= 0 )
		{
			int p = Math.Clamp( posture, 0, 9 );
			if ( !pistol && p is 7 or 8 ) p = 0;
			else if ( pistol && rArmAmp && p >= 7 ) p = 2;
			ply.WeaponPosture = ply.WeaponPosture == p ? 0 : p;
		}
		else
		{
			int next = (ply.WeaponPosture + 1) % 10;
			if ( !pistol && next is 7 or 8 ) next = 9;
			else if ( pistol && rArmAmp && next >= 7 ) next = 0;
			ply.WeaponPosture = next;
		}
		// Exact sh_options.lua:120-122 posture foley
		if ( def is { IsFirearm: true } && ply.WeaponPosture != prev )
			BroadcastRawSoundRpc( $"weapons/zmirli/shared/foley_light{Game.Random.Int( 1, 4 )}.wav", ply.GetEyeTransform().Position, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );
	}

	public void HostInspect()
	{
		if ( !Networking.IsHost || IsReloading ) return;
		InspectUntil = Time.Now + 5f;
		SyncedInspecting = true;
		BroadcastWeaponAnimRpc( "inspect", 0f, false, false, 0.08f );
		var ply = Player;
		var def = ply?.Inventory?.ActiveDef;
		var item = ply?.Inventory?.ActiveItem;
		if ( ply.IsValid() && def is { IsFirearm: true } && item is not null )
		{
			int maxClip = ZInventory.GetEffectiveClipSize( item, def );
			string phrase = ZMath.MagCheckPhrase( item.Clip, maxClip, item.Chambered );
			int bars = maxClip > 0 ? (int)MathF.Ceiling( (float)item.Clip / maxClip * 7f ) : 0;
			int spare = maxClip > 0 ? (int)MathF.Ceiling( (float)ply.Inventory.GetAmmo( def.AmmoType ) / maxClip ) : 0;
			if ( ply.IsLocalHuman ) ShowMagCheckLocal( phrase, bars, spare );
			else ShowMagCheckRpc( phrase, bars, spare );
		}
	}

	public void HostToggleBipod()
	{
		var ply = Player;
		if ( !Networking.IsHost || !ply.IsValid() ) return;
		if ( ply.IsRestingBipod ) { ply.IsRestingBipod = false; return; }
		var eye = ply.GetEyeTransform();
		var tr = Scene.Trace.Ray( eye.Position + eye.Forward * 18f, eye.Position + eye.Forward * 28f + Vector3.Down * 24f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		if ( tr.Hit && tr.Normal.z > 0.7f )
		{
			ply.IsRestingBipod = true;
			ply.RestPosition = ply.WorldPosition;
			ply.RestAngles = ply.SyncedEyeAngles;
		}
	}

	public void HostAdjustCarryDist( float delta )
	{
		if ( !Networking.IsHost ) return;
		_grabDist = Math.Clamp( _grabDist + delta, 10f, 40f );
	}

	private Vector3 GetCameraSprayValues( ZPlayer ply )
	{
		var spray = _eyeSpray + ply.ViewPunch2 * 0.25f + ply.ViewPunch3 * 0.25f;
		var baseRot = ply.LocalEyeRotation;
		return (baseRot * (spray * 8f).ToRotation()).Forward - baseRot.Forward;
	}

	private static Vector3 ClampCamShift( Vector3 shift, float maxLen = 4.5f )
	{
		float sq = shift.LengthSquared;
		return sq > maxLen * maxLen ? shift * (maxLen / MathF.Sqrt( sq )) : shift;
	}

	/// <summary>Exact SWEP:Camera (homigrad_base/cl_camera.lua:164-377) + hands/melee/tpik camera bob.</summary>
	public bool ApplyWeaponCamera( ZPlayer ply, Vector3 eyePos, Angles eyeAng, ref ZCameraView view, float velLen )
	{
		if ( !ply.IsValid() ) return false;
		if ( ply.Organism.IsValid() && (!ply.Organism.Alive || ply.Organism.Otrub) )
		{
			view.Origin = eyePos;
			view.Angles = eyeAng;
			return true;
		}

		var def = ply.Inventory?.ActiveDef;
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		bool faked = ply.Fake?.IsFaked == true;
		_switchCamOffset = ZMath.LerpVectorFT( 0.16f, _switchCamOffset, Vector3.Zero, dt );
		_switchCamFovDelta = ZMath.LerpFT( 0.16f, _switchCamFovDelta, 0f, dt );

		if ( def is null || def.Category == ZWeaponCategory.Hands )
		{
			// Exact weapon_hands_sh.lua:235-260 (dampened while faked; Shift is left-hand grab, not sprint!)
			_handsWalkLerp = MathX.Lerp( _handsWalkLerp, ply.GetVelocity().LengthSquared, ZMath.LerpFrameTime2( 0.1f, dt ) );
			float walk = Math.Clamp( _handsWalkLerp / 10000f, 0f, 1f );
			if ( faked ) walk *= 0.15f;
			_handsHuyTime += walk * dt * 4f;
			if ( !faked && ply.IsSprintingInput ) walk *= 2f;
			float x = MathF.Cos( _handsHuyTime ) * MathF.Sin( _handsHuyTime ) * walk;
			float y = MathF.Sin( _handsHuyTime ) * walk;
			var er = view.RotationOverride ?? eyeAng.ToRotation();
			if ( !faked ) eyePos -= er.Up * walk;
			eyePos = eyePos - er.Up * (x * 0.5f) - er.Right * (y * 0.5f);
			_fovModeLerp = ZMath.LerpFT( 0.16f, _fovModeLerp, 0f, dt );
			_fovShotLerp = ZMath.LerpFT( 0.16f, _fovShotLerp, 0f, dt );
			_lastAppliedAdsOffset = Vector3.Zero;
			_lastAppliedFovDelta = 0f;
			view.Fov = MathF.Max( 40f, view.Fov + _switchCamFovDelta );
			view.Origin = eyePos + _switchCamOffset - ClampCamShift( ply.AngleDiffLocalVec * (faked ? 35f : 150f) ) - (ply.PosDiff * (faked ? 0.15f : 0.5f));
			return true;
		}

		if ( !def.IsFirearm )
		{
			if ( def.Category != ZWeaponCategory.Melee )
			{
				_handsWalkLerp = MathX.Lerp( _handsWalkLerp, ply.GetVelocity().LengthSquared, ZMath.LerpFrameTime2( 0.1f, dt ) );
				float walk = Math.Clamp( _handsWalkLerp / 10000f, 0f, 1f );
				if ( faked ) walk *= 0.15f;
				_handsHuyTime += walk * dt * 8f;
				float x = MathF.Cos( _handsHuyTime ) * MathF.Sin( _handsHuyTime ) * walk;
				float y = MathF.Sin( _handsHuyTime ) * walk;
				var er = view.RotationOverride ?? eyeAng.ToRotation();
				if ( !faked ) eyePos -= er.Up * walk;
				eyePos = eyePos - er.Up * (x * 0.5f) - er.Right * (y * 0.5f);
			}
			_fovModeLerp = ZMath.LerpFT( 0.16f, _fovModeLerp, 0f, dt );
			_fovShotLerp = ZMath.LerpFT( 0.16f, _fovShotLerp, 0f, dt );
			_lastAppliedAdsOffset = Vector3.Zero;
			_lastAppliedFovDelta = 0f;
			view.Fov = MathF.Max( 40f, view.Fov + _switchCamFovDelta );
			view.Origin = eyePos + _switchCamOffset - ClampCamShift( ply.AngleDiffLocalVec * (faked ? 35f : 150f) ) - (ply.PosDiff * (faked ? 0.15f : 0.5f));
			return true;
		}

		float ergo = _rigExact?.Ergonomics > 0.01f ? _rigExact.Ergonomics : Math.Clamp( def.Ergonomics, 0.5f, 1.5f );
		float weight = _rigExact?.Weight > 0.05f ? _rigExact.Weight : MathF.Max( def.Weight, 0.5f );
		float k = _adsBlend;
		bool zoom = (ply.EffectiveAiming || DebugForceAds) && !IsReloading && (faked || _lerpCloseAnim * _closeAnimDis < 3f) && !IsShotgunReloadActive;

		bool hasZoomPos = GetZoomPos( ply, eyePos, out var posZoom, out var zoomAng2 );

		// ADS settle & pain/breath wobble (cl_camera.lua:187-217)
		bool justZoomed = zoom && !_wasZooming;
		_wasZooming = zoom;
		bool cocking = IsShotgunReloadActive || IsReloading;
		var org = ply.Organism;
		bool inPain = org is not null && org.Pain > 50f;
		float painMul = org is not null ? (0.5f - Math.Clamp( (org.Pain - 50f) / 50f, 0f, 0.5f )) * 2f : 1f;
		if ( justZoomed || cocking || _shot2Pulse >= 0.99f ) _lastZoomStart = Time.Now;
		float tta = Math.Clamp( weight / 4f, 0.25f, 1f ) * 0.5f;
		float minWob = inPain
			? (1f - 0.9f * painMul)
			: (0.10f * (Math.Clamp( velLen / 200f * (ply.IsCrouching ? 0.5f : 1f), 0f, 1f ) * 15f + 1f));
		// GLua-safe clamp: minWob reaches 1.6 while jogging/sprinting (> 1f) which crashed Math.Clamp!
		float slowlyZooming = ZMath.Clamp( (_lastZoomStart - Time.Now + tta) / tta, minWob, 1f );
		if ( Time.Now >= _nextRandomPosTime )
		{
			_nextRandomPosTime = Time.Now + 0.1f * (inPain ? 0.1f : 1f);
			float s1 = Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f;
			float s2 = Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f;
			float breathMul = (_lastZoomStart - Time.Now + tta < 0f && org is { HoldingBreath: true }) ? 0.25f : 1f;
			_randomPos = new Vector3( s1 * Game.Random.Float( 0.25f, 0.35f ), s2 * Game.Random.Float( 0.5f, 0.75f ), Game.Random.Float( -0.1f, 0.45f ) )
				* ((inPain ? 1.5f - painMul : 1f) * breathMul * 0.5f);
		}
		_randomPosL = ZMath.LerpVectorFT( 0.05f * (inPain ? 25f - 24f * painMul : 1f), _randomPosL, _randomPos, dt );
		float sRate = ((_shot2Pulse >= 0.99f ? 0.6f : MathF.Max( 0.01f, 0.06f - _shot2Pulse * 0.4f )) * (cocking ? 0.25f : 1f));
		_scopedLerpAddVec = ZMath.LerpVectorFT( sRate, _scopedLerpAddVec, _randomPosL * ((justZoomed ? 0.5f : 1f) * (_shot2Pulse >= 0.99f ? 0.8f : 0.5f) * 3f * slowlyZooming), dt );
		if ( !ZConVars.OldSights && hasZoomPos )
			posZoom += _scopedLerpAddVec;

		// Adrenaline jitter (cl_camera.lua:264-271 — active for any adrenaline > 0, keep decaying to zero)
		if ( org is not null && org.Adrenaline > 0.001f )
		{
			float k4 = org.Adrenaline * 0.01f;
			_lerpedAdren += ZMath.AngleRand( -k4 * 2f, k4 * 2f ) * 0.2f;
		}
		if ( MathF.Abs( _lerpedAdren.pitch ) + MathF.Abs( _lerpedAdren.yaw ) + MathF.Abs( _lerpedAdren.roll ) > 0.0001f )
		{
			_lerpedAdren = ZMath.LerpAngleFT( 0.1f, _lerpedAdren, Angles.Zero, dt );
			ply.AddEyeAnglesDelta( _lerpedAdren );
		}

		// Camera spray & post-shot jitter (cl_camera.lua:287-326)
		bool pistol = IsPistolHold( def, _rigExact );
		float mulHuy = (pistol || (_rigExact?.PistolKinda ?? false)) ? 2f : (((ply.WeaponPosture == 1 && !zoom) || ply.WeaponPosture is 7 or 8) ? 2f : 0.75f);
		float shit = 0.2f * mulHuy;
		float ap3 = GetAnimShoot2( shit, weight ) / shit;
		float nbFactor = _lastNumBullet > 1 ? _lastNumBullet : (_curExact?.NumBullet ?? 3);
		float shit2 = (1f / weight) * (nbFactor / 3f);
		if ( hasZoomPos && MathF.Abs( ap3 ) > 0.01f )
		{
			float psm = Math.Clamp( ZConVars.PostShakeMul, 0f, 1f );
			posZoom += ZMath.VectorRand( -psm, psm ) * (ap3 * shit2);
		}

		float gx = Math.Clamp( ZConVars.GunOriginX, -4f, 4f );
		float sprayMult = ((gx / 4f + 1f) * 0.5f + 1f) * 0.5f; // exact cl_camera.lua:289 (0.75 at gx=0)
		var animPos = _addAng.yaw / 20f + _addAng2.yaw / 20f - _addPos2.y / 15f;
		var sprayUp = faked ? (view.RotationOverride ?? eyeAng.ToRotation()).Up : ply.LocalEyeRotation.Up;
		var spray = GetCameraSprayValues( ply ) * sprayMult + sprayUp * (animPos * 6f * k * sprayMult);

		var rawAdsOffset = hasZoomPos ? (posZoom - eyePos) * k : Vector3.Zero;
		_lastAppliedAdsOffset = rawAdsOffset;
		var outputPos = eyePos + rawAdsOffset + _switchCamOffset;
		bool useQuatRot = view.RotationOverride.HasValue;
		var outputRot = view.RotationOverride ?? eyeAng.ToRotation().Normal;
		var outputAng = eyeAng;
		// Fake ADS cone-clamp alignment (cl_camera.lua:310 parity): NEVER slerp outputAng onto the live recoiling
		// barrel (zoomAng2 has Podkid +20deg yaw & ViewPunch2 baked in!). Only apply the pure un-recoiled head-cone
		// clamp delta (Identity whenever aiming within 75 deg of head) so fake ADS recoil matches standing ADS cleanly!
		if ( faked && hasZoomPos && _hasFakeUnrecoiledAimRot && k > 0.001f )
		{
			var localEyeRot = ply.LocalEyeRotation;
			var coneDelta = (_fakeUnrecoiledAimRot * localEyeRot.Inverse).Normal;
			float dotId = MathF.Abs( coneDelta.w );
			if ( dotId < 0.99995f )
			{
				var alignedRot = (coneDelta * outputRot).Normal;
				outputRot = Rotation.Slerp( outputRot, alignedRot, Math.Clamp( k, 0f, 1f ) ).Normal;
				outputAng = outputRot.Angles();
			}
		}
		if ( zoom || (!faked && (Input.Down( "Run" ) || ply.IsSprintingInput)) )
			ply.OffsetView = ZMath.LerpAngleFT( 0.07f, ply.OffsetView, Angles.Zero, dt );

		var localDeltaAng = _eyeSpray * -10f;
		outputPos += -ClampCamShift( (ply.AngleDiffLocalVec * (30f * (-k + 2f) * 2f)) / MathF.Max( ergo, 0.25f ) )
			+ ply.PosDiff23 * (0.25f * (-k + 1.25f));
		outputPos += spray * 1.1f;

		float s3 = MathF.Abs( _sprayAngles.roll );
		if ( s3 > 0.001f )
			localDeltaAng += new Angles( Game.Random.Float( -s3, s3 ) * 12f, Game.Random.Float( -s3, s3 ) * 12f, Game.Random.Float( -s3, s3 ) * 60f ) * 0.7f;

		if ( ZConVars.RealismCam )
		{
			outputPos -= ClampCamShift( ply.AngleDiffLocalVec * 150f );
			var ra = ply.AngleDiff * -5f;
			ra.roll *= 0.5f;
			localDeltaAng += ra;
		}

		if ( useQuatRot )
		{
			if ( localDeltaAng != Angles.Zero )
				outputRot = (outputRot * localDeltaAng.ToRotation()).Normal;
			outputAng = outputRot.Angles();
		}
		else
		{
			outputAng += localDeltaAng;
		}

		// ADS FOV: 60 deg for optic (PiP handles actual magnification!), 80 deg for iron/holo
		_shotPulse = ZMath.LerpFT( 0.1f, _shotPulse, 0f, dt );
		_shot2Pulse = ZMath.LerpFT( 0.1f, _shot2Pulse, 0f, dt );
		float suicVal = IsSuiciding ? Math.Clamp( SuicideElapsed / 4f, 0f, 1f ) * 20f : 0f;
		_fovShotLerp = MathX.Lerp( _fovShotLerp, -suicVal + _shotPulse * 5f, ZMath.LerpFrameTime2( 0.01f, dt ) );
		float fovModeDelta = 0f;
		if ( !ZConVars.NoFovZoom )
		{
			float hgFov = Math.Clamp( (int)ZConVars.Fov, 75, 100 );
			float targetDelta = (IsUsingOptic && !UsingBackupSight) ? (-15f - (hgFov - 75f)) : -(hgFov - 80f);
			_fovModeLerp = ZMath.LerpFT( 0.12f, _fovModeLerp, targetDelta, dt );
			fovModeDelta = _fovModeLerp * k;
		}
		_lastAppliedFovDelta = _fovShotLerp + fovModeDelta;
		view.Fov = MathF.Max( 40f, view.Fov + _lastAppliedFovDelta + _switchCamFovDelta );

		view.Origin = outputPos;
		view.Angles = outputAng;
		if ( useQuatRot ) view.RotationOverride = outputRot;
		return true;
	}
}

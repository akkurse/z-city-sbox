namespace ZCity;

public sealed partial class ZPlayer
{
	// Exact sh_inertia.lua state
	private float _currentSpeed = 85f;
	private float _moveSpeed = 280f; // ply.move = RunSpeed * 1.1 * k (used for next tick & footstep punch)
	private bool _hasMoveSpeed;
	private Vector3 _movementInertia;
	private Vector3 _lastVelocity;
	private float _lastChangeVelocity;
	private Angles _prevSlipEyeAngles;
	private float _crouchCooldownUntil;
	private bool _oldCrouched;
	private bool _airForcedDuck;
	private bool _prevNetDuck;
	private float _lastJumpPressTime = -10f;
	private float _lastDuckPressTime = -10f;
	private float _lastBreathRpcTime = -10f;
	private bool _kickStartedDucked;
	private bool _wasInLegKick;
	private bool _forceDuckThisTick;
	private bool _pendingForceDuck;
	private bool _prevFixedDucking;
	private Vector3 _prevFixedPos;
	private bool _hasPrevFixedPos;
	private float _lastNormalJumpAt = -10f;
	private float _lastDuckTransitionAt = -10f;
	private float _normalJumpMaxZ = 224f;
	private float _externalKnockbackUntil = -10f;
	private bool _sprintExhausted;
	private float _lastJumpStaminaAt = -10f;
	private float _lastStartCommandTime = -1f;
	private bool _hasSentClientLocoState;
	private bool _sentClientDucking, _sentClientOnGround, _sentClientSwimming, _sentClientClimbing;
	private bool _hasClientLocoReport;
	private bool _clientReportedDucking, _clientReportedOnGround = true, _clientReportedSwimming, _clientReportedClimbing;
	private float _localAirborneFallSpeed;
	private float _clientReportedLandFallSpeed;
	private float _airbornePeakZ;
	private bool _wasHostAirborne;
	private float _lastHostGroundZ;
	private bool _hasHostGroundZ;
	private bool _wasFrozenForMapLoad;
	private Vector3 _mapFreezePos;
	private bool _wasNoclip;
	private float _noclipGraceUntil = -10f;

	// Footstep, ladder & ground-transition state (sh_footsteps.lua + CP_detectland)
	private float _lastStepTime;
	private float _ladderStepDist;
	private int _stepCount;
	private bool _leftStep;
	private bool _prevOnGround = true;
	private float _prevDownSpeed;
	private bool _artificerAirJumped;
	private bool _isGrappling;

	// Standalone hold-breath toggle (hmcd_holdbreath / HoldBreath bind for gas/water)
	public static bool StandaloneHoldBreath { get; set; }

	// Client-only inertia view tilt (fed by sh_inertia.lua:370-374, consumed in HGAddView)
	public Angles MovementInertiaAddView { get; set; }
	public float MoveMaxSpeed => _moveSpeed;
	public float CurrentMoveSpeed => _currentSpeed;
	public Vector3 MovementInertia => _movementInertia;

	private void ResetFallTracking()
	{
		_airborneFallSpeed = 0f;
		_localAirborneFallSpeed = 0f;
		_clientReportedLandFallSpeed = 0f;
		_wasHostAirborne = false;
		_hasHostGroundZ = false;
		_prevDownSpeed = 0f;
	}

	[Rpc.Host]
	public void RequestToggleNoclipRpc()
	{
		Server_RequestToggleNoclip();
	}
	private void TickNoclipFlight( float dt )
	{
		if ( !IsNoclip || !IsLocalHuman || KeyboardModalOpen ) return;
		if ( !Organism.IsValid() || !Organism.Alive ) return;

		var eyeRot = LocalEyeAngles.ToRotation();
		float fwd = (Input.Down( "Forward" ) ? 1f : 0f) - (Input.Down( "Backward" ) ? 1f : 0f);
		float side = (Input.Down( "Right" ) ? 1f : 0f) - (Input.Down( "Left" ) ? 1f : 0f);
		float up = (Input.Down( "Jump" ) ? 1f : 0f) - (Input.Down( "Duck" ) ? 1f : 0f);

		var move = eyeRot.Forward * fwd + eyeRot.Right * side + Vector3.Up * up;
		if ( move.LengthSquared > 0.001f )
		{
			float speed = Input.Down( "Run" ) ? 1200f : Input.Down( "Walk" ) ? 150f : 480f;
			WorldPosition += move.Normal * speed * dt;
			Transform.ClearInterpolation();
		}
		ResetFallTracking();
		SyncedVelocity = Vector3.Zero;
		SyncedOnGround = false;
	}

	private bool _wasFakedMove;

	[Rpc.Owner]
	public void ApplyOwnerFakeExitRpc( Vector3 standPos, Vector3 vel )
	{
		if ( !ZFakeRagdoll.IsFinite( standPos ) ) return;
		_wasFakedMove = false;
		ResetFallTracking();
		WorldPosition = standPos;
		Transform.ClearInterpolation();
		_prevFixedPos = standPos;
		_hasPrevFixedPos = true;
		_prevFixedDucking = true;
		_airForcedDuck = false;
		_pendingForceDuck = true;
		_forceDuckThisTick = true;
		if ( Controller.IsValid() )
		{
			Controller.UpdateDucking( true );
		}
		SetStandingVisible( true );
		if ( Controller.IsValid() && Controller.Body.IsValid() && ZFakeRagdoll.IsFinite( vel ) )
		{
			Controller.Body.Velocity = vel;
		}
	}

	private static float CalcVector2DAngle( Vector3 v ) => MathF.Atan2( v.y, v.x ) * (180f / MathF.PI);

	private static (float Forward, float Side) CalcForwardSideMoves( Vector3 inertia, float yawDeg )
	{
		if ( inertia.LengthSquared < 0.0001f ) return (0f, 0f);
		float angDiff = ZMath.AngleDifference( CalcVector2DAngle( inertia ), yawDeg ) * (MathF.PI / 180f);
		return (MathF.Cos( angDiff ), -MathF.Sin( angDiff ));
	}

	private static Vector3 ForwardSideToVector2D( float fm, float sm, float yawDeg )
	{
		float yr = yawDeg * (MathF.PI / 180f);
		float y90 = (yawDeg + 90f) * (MathF.PI / 180f);
		var v = new Vector3( fm * MathF.Cos( yr ) - sm * MathF.Cos( y90 ), fm * MathF.Sin( yr ) - sm * MathF.Sin( y90 ), 0f );
		return v.LengthSquared > 0.00001f ? v.Normal : Vector3.Zero;
	}

	void PlayerController.IEvents.PreInput()
	{
		if ( !Controller.IsValid() || !Organism.IsValid() || !Organism.Alive ) return;
		if ( IsNoclip )
		{
			Controller.UseInputControls = false;
			Controller.WishVelocity = Vector3.Zero;
			Controller.JumpSpeed = 0f;
			return;
		}
		bool faked = Fake.IsValid() && Fake.IsFaked;
		if ( faked && !ZConVars.RagdollCombat )
		{
			Controller.UseInputControls = false;
			Controller.WishVelocity = Vector3.Zero;
			Controller.DuckDuration = CrouchDuckDuration;
			Controller.UnduckDuration = CrouchUnduckDuration;
			_movementInertia = Vector3.Zero;
			_lastVelocity = Vector3.Zero;
			_currentSpeed = ZConVars.MoveCrouchWalkSpeed;
			MovementInertiaAddView = Angles.Zero;
			_airForcedDuck = false;
			_oldCrouched = false;
			_crouchCooldownUntil = 0f;
			_forceDuckThisTick = false;
			_pendingForceDuck = false;
			_hasPrevFixedPos = false;
			_sprintExhausted = false;
			return;
		}
		if ( IsFrozen || ZGameManager.Current?.IsPlayersFrozen == true || ZMapLoader.IsLoadingMap || KeyboardModalOpen || Organism.Otrub || !Organism.CanMove )
		{
			Controller.UseInputControls = false;
			Controller.WishVelocity = Vector3.Zero;
			Controller.DuckDuration = CrouchDuckDuration;
			Controller.UnduckDuration = CrouchUnduckDuration;
			_airForcedDuck = false;
			_oldCrouched = false;
			_crouchCooldownUntil = 0f;
			_forceDuckThisTick = false;
			_pendingForceDuck = false;
			_hasPrevFixedPos = false;
			_sprintExhausted = false;
			return;
		}

		Controller.UseInputControls = !IsBot;
		Controller.DuckDuration = CrouchDuckDuration;
		_forceDuckThisTick = false;

		if ( IsLocalHuman )
		{
			float now = Time.Now;
			bool unfaking = Fake.IsValid() && Fake.IsUnfaking;
			bool vomiting = Organism.GetVomitRemaining() > 0f;
			bool inLegKick = LegKickUntil > now;
			bool ptrdReloading = (Weapons?.IsReloading ?? false) && Inventory?.ActiveWeaponId is "weapon_ptrd" or "weapon_ptrd_fun_auto";

			// Prevent backward sprinting (sh_inertia.lua:115)
			if ( !faked && Input.Down( "Backward" ) && !Controller.IsDucking )
				Input.Clear( "Run" );

			// Leg kick movement & crouch posture lock (sv_legkick.lua:215-235)
			if ( inLegKick )
			{
				if ( !Controller.IsOnGround || faked )
				{
					_wasInLegKick = false;
					inLegKick = false;
				}
				else
				{
					if ( !_wasInLegKick ) _kickStartedDucked = Controller.IsDucking || Input.Down( "Duck" );
					_wasInLegKick = true;
					Input.Clear( "Left" );
					Input.Clear( "Right" );
					Input.Clear( "Jump" );
				}
			}
			else
			{
				_wasInLegKick = false;
			}

			// PTRD reload strafe/jump/duck lock (weapon_ptrd.lua:206-215)
			if ( ptrdReloading )
			{
				Input.Clear( "Left" );
				Input.Clear( "Right" );
				Input.Clear( "Jump" );
				Input.Clear( "Duck" );
			}

			// AntiCrouchSpam 0.35s cooldown on ground (sv_util.lua:1877-1889) & HG_AntiGmodPVP mid-air crouch lock (sh_inertia.lua:555-564)
			bool duckDown = Input.Down( "Duck" );
			if ( !Controller.IsOnGround && !Controller.IsSwimming && !Controller.IsClimbing )
			{
				if ( _oldCrouched != duckDown )
					_airForcedDuck = true;
			}
			else
			{
				_airForcedDuck = false;
				if ( !unfaking && !vomiting && !inLegKick && !ptrdReloading )
				{
					if ( _oldCrouched && !duckDown )
						_crouchCooldownUntil = now + 0.35f;
					if ( now < _crouchCooldownUntil )
						Input.Clear( "Duck" );
				}
			}

			// Brain damage > 0.05 jump/duck swap (sh_inertia.lua:154-175)
			bool brainForceDuck = false;
			if ( Organism.BrainNorm > 0.05f )
			{
				float ba = Math.Clamp( (Organism.BrainNorm - 0.05f) * MathF.Sin( now + 10f ) * 20f, -2f, 2f );
				if ( ba > 1f && Input.Down( "Jump" ) ) { Input.Clear( "Jump" ); brainForceDuck = true; }
				else if ( ba < -1f && Input.Down( "Duck" ) )
				{
					Input.Clear( "Duck" );
					if ( Controller.IsOnGround && Controller.JumpSpeed > 10f && !inLegKick && !ptrdReloading && !Organism.Handcuffed && now - _lastNormalJumpAt >= 0.25f )
					{
						_lastNormalJumpAt = now;
						_normalJumpMaxZ = MathF.Max( Controller.JumpSpeed * 1.12f, 10f );
						Controller.Jump( Vector3.Up * Controller.JumpSpeed );
					}
				}
			}

			// Vomiting retch viewpunch (sh_inertia.lua:178-182)
			if ( vomiting )
				AddCameraPunch( new Angles( 1f, 0f, 0f ) * Math.Clamp( Time.Delta * 12f, 0.05f, 0.5f ) );

			// Bipod resting auto-duck (homigrad_base/shared.lua:2735-2773)
			bool bipodForceDuck = IsRestingBipod && (SyncedEyeAngles.pitch < -10f || RestPosition.z < WorldPosition.z + 30f);

			bool forceDuck = unfaking || vomiting || _airForcedDuck || brainForceDuck || bipodForceDuck || (inLegKick && _kickStartedDucked);
			_forceDuckThisTick = forceDuck;
			_pendingForceDuck = forceDuck;
			if ( forceDuck )
			{
				// Never call Controller.UpdateDucking(true) inside PreInput/OnUpdate (would teleport +36u mid-render-frame & desync Rubikon);
				// OnFixedUpdate applies _pendingForceDuck inside the physics step with safe Source-1 +18u air-tuck clamping.
				Controller.UnduckDuration = 999f;
			}
			else
			{
				Controller.UnduckDuration = CrouchUnduckDuration;
				if ( inLegKick && !_kickStartedDucked )
					Input.Clear( "Duck" );
			}

			// Authentic sh_inertia.lua: no invented Stamina<20 or cooldown lockout (low stamina lowers JumpSpeed naturally)
			bool blockJump = unfaking || vomiting || inLegKick || forceDuck || Organism.Handcuffed || ptrdReloading;
			if ( blockJump )
				Input.Clear( "Jump" );

			if ( !blockJump && Input.Pressed( "Jump" ) )
			{
				_lastJumpPressTime = now;
				if ( Controller.IsOnGround && Controller.JumpSpeed > 10f )
				{
					_lastNormalJumpAt = now;
					_normalJumpMaxZ = MathF.Max( Controller.JumpSpeed * 1.12f, 10f );
				}
				if ( !Networking.IsHost ) NotifyJumpPressedRpc();
			}
			if ( Input.Pressed( "Duck" ) ) _lastDuckPressTime = now;
		}

		StepZCityInertia( Time.Delta, isClient: IsLocalHuman );
	}

	void PlayerController.IEvents.OnJumped()
	{
		if ( !Controller.IsValid() || !Organism.IsValid() || !Organism.Alive ) return;
		if ( Controller.JumpSpeed <= 10f ) return;

		// Prevent MoveModeWalk's PreventGrounding(0f) from re-grounding on slopes/steps/props 1 tick after takeoff and stacking JumpSpeed!
		Controller.PreventGrounding( 0.15f );
		_lastNormalJumpAt = Time.Now;
		_normalJumpMaxZ = MathF.Max( Controller.JumpSpeed * 1.12f, 10f );
		if ( Controller.Body.IsValid() && Time.Now > _externalKnockbackUntil && Controller.Body.Velocity.z > _normalJumpMaxZ )
			Controller.Body.Velocity = Controller.Body.Velocity.WithZ( _normalJumpMaxZ );

		if ( IsLocalHuman )
		{
			RequestJumpStaminaRpc( Controller.JumpSpeed / 10f );
			if ( ZConVars.JumpGunViewPunch )
			{
				AddCameraPunch( new Angles( -1f, 0f, 0f ) );
				AddGunPunch( new Angles( Game.Random.Float( 3f, 5f ), Game.Random.Float( -2f, 0.5f ), 0f ) );
			}
		}
		else if ( Networking.IsHost && IsBot )
		{
			ApplyHostJumpStamina();
		}
	}

	private float ComputeInertiaK( float weightMul )
	{
		var org = Organism;
		float cons = org.Consciousness * Math.Clamp( org.Blood / 4000f, 0.5f, 1f );
		float consMul = Math.Clamp( (cons - 1f) * 4f + 1f, 0.1f, 1f );

		float k = MathF.Min( weightMul / MathF.Max( ZConVars.MoveWeightMul, 0.01f ), 1f );
		k *= Math.Clamp( consMul, 0.7f, 1f );
		k *= Math.Clamp( 1f - (org.Temperature - 38f) * 0.25f, 0.5f, 1f );
		k *= Math.Clamp( (org.Temperature - 35f) * 0.25f + 1f, 0.5f, 1f );
		k *= Math.Clamp( MathF.Round( org.Stamina ) / 120f, Math.Clamp( ZConVars.MoveStaminaDebuff, 0f, 1f ), 1f );
		k *= Math.Clamp( 5f / (org.Immobilization + 1f), 0.45f, 1f );
		k *= Math.Clamp( org.Blood / 5000f, 0f, 1f );
		k *= Math.Clamp( 10f / (org.Shock + 1f), 0.45f, 1f );
		k *= MathF.Min( MathF.Round( org.Adrenaline, 1 ) / 24f, 0.3f ) + 1f;

		float legL = org.LLeg >= 0.5f ? MathF.Max( 1f - org.LLeg, 0.6f ) : 1f;
		float legR = org.RLeg >= 0.5f ? MathF.Max( 1f - org.RLeg, 0.6f ) : 1f;
		k *= Math.Clamp( legL * legR * (org.Analgesia + 1f), 0f, 1f );
		k *= (org.LLegDislocation ? 0.75f : 1f) * (org.RLegDislocation ? 0.75f : 1f);
		k *= org.Pelvis >= 1f ? 0.4f : 1f;

		float carryMass = Weapons?.GetCarriedMass() ?? 0f;
		if ( carryMass > 0.01f )
			k *= Math.Clamp( 50f / MathF.Max( carryMass, 1f ), 0.5f, 1f );

		k *= Math.Clamp( 20f / (org.Pain + 1f), 0.01f, 1f );
		k = MathF.Max( k, 0.1f ); // floor 20/200
		if ( org.GetVomitRemaining() > 0f || (Networking.IsHost && org.VomitingUntil > 0f && org.VomitingUntil > Time.Now - 3f) ) k *= 0.25f; // sh_inertia.lua:404

		// Slugcat (except Rivulet), HeadcrabZombie & Furry use explicit class movement hooks (not blanket SpeedMul)
		if ( PlayerClass is not (ZPlayerClassId.Slugcat or ZPlayerClassId.Furry or ZPlayerClassId.HeadcrabZombie) )
		{
			var cls = ZClassDatabase.Get( PlayerClass );
			k *= cls.SpeedMul;
		}
		return k;
	}

	private void StepZCityInertia( float rawDt, bool isClient )
	{
		if ( !Controller.IsValid() || !Organism.IsValid() || !Organism.Alive ) return;

		float now = Time.Now;
		if ( _lastStartCommandTime == now ) return; // Guard against double-stepping bots in PreInput + OnFixedUpdate
		float dt = _lastStartCommandTime > 0f ? Math.Clamp( now - _lastStartCommandTime, 0.001f, 0.05f ) : Math.Clamp( rawDt, 0.001f, 0.05f );
		_lastStartCommandTime = now;

		bool isRivulet = PlayerClass == ZPlayerClassId.Slugcat && SlugcatVariant == 3;
		float baseRun = isRivulet
			? 1000f
			: (Organism.BerserkActive ? MathF.Min( 500f, 400f + 25f * Organism.Berserk ) : ZConVars.MoveRunSpeed);
		float walkSpeed = ZConVars.MoveWalkSpeed;
		float slowWalkSpeed = ZConVars.MoveSlowWalkSpeed;
		float crouchSpeed = ZConVars.MoveCrouchWalkSpeed;

		float weight = GetTotalWeight();
		float weightMul = ZMath.CalculateWeight( weight, 140f );
		weightMul = MathF.Max( weightMul > 0.9f ? 1f : weightMul / 0.9f, 0.1f );

		var vel = Controller.Velocity;
		var flatVel = vel.WithZ( 0f );
		float velLen = flatVel.Length;

		// Input axes (Source convention: fm forward, sm right; s&box AnalogMove.x fwd, .y left -> sm = -y)
		var moveIn = isClient && !IsBot ? Input.AnalogMove : NetInputMove;
		float brainMod = Organism.BrainNorm > 0.1f ? MathF.Sin( now * 0.5f ) : 1f;
		float fm = moveIn.x * brainMod;
		float sm = -moveIn.y * brainMod;
		bool slowWalking = isClient && !IsBot ? Input.Down( "Walk" ) : NetInputWalk;
		bool runKey = isClient && !IsBot ? Input.Down( "Run" ) : NetInputRun;
		bool ducking = Controller.IsDucking;
		bool aiming = EffectiveAiming && (Inventory?.ActiveDef?.IsFirearm ?? false);
		bool botMoving = IsBot && (velLen > 5f || Controller.WishVelocity.WithZ( 0f ).LengthSquared > 25f);
		// Low-stamina sprint exhaustion hysteresis (sv_stamina.lua:56 cutoff at 20; recover to 35 to prevent 25Hz FOV/anim/stamina strobe)
		if ( ZConVars.InfStamina || Organism.Stamina >= 35f ) _sprintExhausted = false;
		else if ( Organism.Stamina <= 20f ) _sprintExhausted = true;

		// Gate runnin on !aiming, forward movement & !_sprintExhausted (bots sync local eye-yaw NetInputMove.x so strafe/backpedal never triggers sprint!)
		bool runnin = runKey && !ducking && !aiming && fm > 0.1f && !_sprintExhausted;

		float classGainMul = (isRivulet || PlayerClass == ZPlayerClassId.Furry) ? 5f : 1f;
		float speedGainMul = PlayerClass == ZPlayerClassId.HeadcrabZombie
			? 70f
			: 240f * weightMul * (Organism.Superfighter ? 5f : 1f) * classGainMul * MathF.Max( ZConVars.MoveSpeedGainMul, 0.01f );
		float speedLoseMul = 10000f * MathF.Max( ZConVars.MoveSpeedLoseMul, 0.01f );
		float inertiaBlend = 2000f * weightMul * (Organism.Superfighter ? 100f : 1f);

		// mul = ply.move / RunSpeed (exact sh_inertia.lua:223; preserve zero/clamped _moveSpeed on carry tether!)
		float mul = PlayerClass == ZPlayerClassId.HeadcrabZombie
			? (runnin ? 1.2f : 0.8f)
			: MathF.Max( (_hasMoveSpeed ? _moveSpeed : _currentSpeed) / MathF.Max( baseRun, 1f ), 0.01f );

		// HG_MovementCalc_2 subscribers (legkick, PTRD reload)
		if ( LegKickUntil > now )
		{
			sm = 0f;
			mul = Math.Clamp( 1f - (LegKickUntil - now) * 2f, 0.001f, 1f );
		}
		bool ptrdReloading = (Weapons?.IsReloading ?? false) && Inventory?.ActiveWeaponId is "weapon_ptrd" or "weapon_ptrd_fun_auto";
		if ( ptrdReloading )
		{
			sm = 0f;
			mul = MathF.Min( mul, 0.5f );
		}

		// Sprint ramp & target speed (sh_inertia.lua:235-247 — crouch has strict priority over slowWalk/aiming)
		if ( runnin && (velLen >= 10f || botMoving) )
		{
			_currentSpeed = ZMath.Approach( _currentSpeed, (_hasMoveSpeed ? _moveSpeed : baseRun) * mul, dt * speedGainMul );
		}
		else
		{
			float target = ducking
				? crouchSpeed
				: (slowWalking || aiming ? slowWalkSpeed : walkSpeed);
			_currentSpeed = ZMath.Approach( _currentSpeed, target * mul, dt * speedLoseMul );
		}

		// Sharp-turn deceleration: 0.007 * 0.25 * 200 = 0.35 (sh_inertia.lua:251-275; only decelerate, never speed up)
		float change = MathF.Abs( ZMath.AngleDifference( CalcVector2DAngle( _lastVelocity ), CalcVector2DAngle( flatVel ) ) );
		if ( (_lastVelocity - flatVel).LengthSquared < 0.0001f ) change = _lastChangeVelocity;
		float changeMul = MathF.Abs( _currentSpeed - slowWalkSpeed );
		_lastChangeVelocity = change;
		if ( _currentSpeed > slowWalkSpeed * mul && flatVel.LengthSquared > 100f && _lastVelocity.LengthSquared > 100f )
			_currentSpeed = ZMath.Approach( _currentSpeed, slowWalkSpeed * mul, dt * change * changeMul * 0.35f );

		// Strafe & backward penalties (sh_inertia.lua:285-299)
		float fmN = MathF.Abs( fm ) > 0.05f ? MathF.Sign( fm ) : 0f;
		float smN = MathF.Abs( sm ) > 0.05f ? MathF.Sign( sm ) : 0f;
		float movePen = MathF.Abs( smN ) > 0f ? 1.2f : 1f;
		if ( fmN < 0f ) movePen = MathF.Max( movePen, 1.3f );
		float speed = _currentSpeed / movePen;

		float yaw = (isClient ? _eyeAngles.yaw : SyncedEyeAngles.yaw);
		var inputDir = ForwardSideToVector2D( fmN, smN, yaw );
		var inertiaTo = inputDir * speed;

		// Air & 50u wall-proximity penalty (sh_inertia.lua:302-327)
		float airPen = 1f;
		if ( !Controller.IsOnGround && !Controller.IsSwimming && !Controller.IsClimbing && (fmN != 0f || smN != 0f) && speed > 0.1f )
		{
			var wtr = IgnoreSelf( Scene.Trace.Ray( WorldPosition + Vector3.Up * 8f, WorldPosition + Vector3.Up * 8f + inputDir * 50f ) )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			airPen = wtr.Hit ? 1f : 5f;
			speed /= airPen;
			inertiaTo = inputDir * speed;
		}

		// Friction & MovementInertia per-axis blend (sh_inertia.lua:331-374)
		float fricMul = 0.5f / Math.Clamp( ZConVars.InertiaMul, 0.01f, 5f );
		inertiaBlend *= fricMul;
		if ( !Controller.IsOnGround && !Controller.IsClimbing )
			_movementInertia = _lastVelocity.WithZ( 0f );
		_movementInertia = ZMath.ApproachVector( _movementInertia, inertiaTo, dt * inertiaBlend );

		float inertiaLen = MathF.Sqrt( _movementInertia.x * _movementInertia.x + _movementInertia.y * _movementInertia.y );
		var (fwdMove, sideMove) = CalcForwardSideMoves( _movementInertia, yaw );

		if ( isClient && !IsBot )
		{
			var tilt = MovementInertiaAddView;
			tilt.roll += sideMove * dt * inertiaLen * 0.03f;
			tilt.pitch += MathF.Abs( sideMove ) * dt * inertiaLen * 0.01f;
			MovementInertiaAddView = tilt;
		}

		// Compute k & next-tick ply.move (sh_inertia.lua:377-452)
		float k = ComputeInertiaK( weightMul );
		if ( Weapons is not null && Weapons.TryGetCarryTether( out var carryPos ) )
		{
			var eyePos = GetEyeTransform().Position;
			if ( carryPos.DistanceSquared( eyePos ) > 70f * 70f )
			{
				var toCarry = (carryPos - eyePos).Normal;
				// Use raw input direction so carry tether never deadlocks at 0 when _moveSpeed drops to 0 (sh_inertia.lua:445)
				k = MathF.Max( k * Math.Clamp( Vector3.Dot( inputDir, toCarry ), -1f, 1f ), 0f );
			}
		}
		_moveSpeed = MathF.Max( baseRun * 1.1f * k, 0f );
		_hasMoveSpeed = true;

		float noradAdd = Organism.Noradrenaline > 0f ? 200f * MathF.Round( Organism.Noradrenaline, 1 ) : 0f;
		if ( Controller.IsClimbing )
			inertiaLen = ZConVars.MoveLadderClimbSpeed;
		else if ( noradAdd > 0f && inertiaLen > 0f )
			inertiaLen += noradAdd;

		// Sync PlayerController movement speeds accurately with sh_inertia.lua:513-531 (drive from inertiaLen!)
		float hostMoveMaxSpeed;
		if ( IsBot )
		{
			Controller.WalkSpeed = MathF.Max( 8f, walkSpeed * mul + (noradAdd > 0f ? noradAdd : 0f) );
			Controller.RunSpeed = MathF.Max( 12f, _currentSpeed + noradAdd );
			Controller.DuckedSpeed = MathF.Max( 8f, crouchSpeed * mul );
			hostMoveMaxSpeed = MathF.Max( 1f, speed + noradAdd );
		}
		else if ( Controller.IsClimbing )
		{
			float climb = MathF.Max( 20f, ZConVars.MoveLadderClimbSpeed );
			Controller.WalkSpeed = climb;
			Controller.RunSpeed = climb;
			Controller.DuckedSpeed = climb;
			hostMoveMaxSpeed = climb;
		}
		else
		{
			// Preserve vertical swim speed when swimming without horizontal input; honor hg_inertia 0 cleanly
			float effCap = (!ZConVars.InertiaEnabled || (Controller.IsSwimming && fmN == 0f && smN == 0f))
				? MathF.Max( 1f, speed + noradAdd )
				: MathF.Max( 1f, inertiaLen );
			Controller.WalkSpeed = effCap;
			Controller.RunSpeed = effCap;
			Controller.DuckedSpeed = effCap;
			hostMoveMaxSpeed = effCap;

			// Client directional inertia steering + ViewPunch yaw deflection (sh_inertia.lua:518-531)
			if ( isClient && !Controller.IsSwimming && inertiaLen > 2f
				&& !Input.Down( "Jump" ) && !Input.Pressed( "Jump" ) && (Input.Down( "Duck" ) == Controller.IsDucking) )
			{
				bool wantInertiaSteer = ZConVars.InertiaEnabled
					|| (fmN != 0f || smN != 0f) && Vector3.Dot( _movementInertia.Normal, inputDir ) < 0.7f;
				if ( wantInertiaSteer )
				{
					float fwangs = (ViewPunch2.yaw + ViewPunch3.yaw) * (MathF.PI / 180f);
					float cf = MathF.Cos( fwangs );
					float sf = MathF.Sin( fwangs );
					float dfm = fwdMove * cf + sideMove * sf;
					float dsm = sideMove * cf + fwdMove * sf;
					var wishDir = ForwardSideToVector2D( dfm, dsm, yaw );
					Controller.UseInputControls = false;
					Controller.WishVelocity = wishDir * inertiaLen;
				}
			}
		}

		// Sync Organism.MoveMaxSpeed on Host (sv_stamina.lua:136 ply.organism.moveMaxSpeed = move:GetMaxSpeed())
		if ( Networking.IsHost )
			Organism.MoveMaxSpeed = hostMoveMaxSpeed;

		// Jump power: DEFAULT_JUMP_POWER * min(k, 1.1) * superfighter?1.5:1 * JumpPowerMul (sh_inertia.lua:516)
		float classJumpMul = isRivulet ? 2f : (PlayerClass == ZPlayerClassId.Furry ? 1.5f : 1f);
		float jump = (!Organism.Handcuffed && LegKickUntil <= now && Organism.GetVomitRemaining() <= 0f && !ptrdReloading)
			? 200f * MathF.Min( k, 1.1f ) * (Organism.Superfighter ? 1.5f : 1f) * classJumpMul
			: 0f;
		if ( ZGameManager.Current?.ModeId == ZGameModeId.Homicide && ZGameManager.Current.HomicideSubMode == ZHomicideSubMode.SuperMario )
			jump *= 1.6f;
		Controller.JumpSpeed = jump;

		_lastVelocity = flatVel;
		// Track real duck button release (not _airForcedDuck) so crouch-jump landings don't trigger a spurious 0.35s cooldown
		_oldCrouched = isClient && !IsBot ? Input.Down( "Duck" ) : NetInputDuck;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Controller.IsValid() || !Organism.IsValid() || !Organism.Alive ) return;

		// Freeze gravity & physics while a s&box Workshop map is downloading/mounting so neither host nor remote clients ever fall into the void!
		bool awaitingMap = ZMapLoader.IsLoadingMap;
		if ( awaitingMap )
		{
			if ( !_wasFrozenForMapLoad )
			{
				_wasFrozenForMapLoad = true;
				_mapFreezePos = WorldPosition;
			}
			ResetFallTracking();
			Controller.WishVelocity = Vector3.Zero;
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.Gravity = false;
				Controller.Body.Velocity = Vector3.Zero;
			}
			if ( IsLocalHuman || (Networking.IsHost && IsBot) )
			{
				WorldPosition = _mapFreezePos;
				Transform.ClearInterpolation();
			}
			return;
		}
		if ( _wasFrozenForMapLoad )
		{
			_wasFrozenForMapLoad = false;
			ResetFallTracking();
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.Gravity = true;
				Controller.Body.Velocity = Vector3.Zero;
			}
			if ( IsLocalHuman )
			{
				var loader = ZMapLoader.FindOrCreate( Scene );
				if ( loader.IsValid() && loader.TrySnapToSolidFloor( WorldPosition, out var grounded, upProbe: 64f, downDist: 512f ) )
				{
					WorldPosition = grounded;
					Transform.ClearInterpolation();
				}
			}
		}

		// Admin Noclip physics suspension (disables collider + gravity + body motion so flight passes through walls with zero fall damage)
		if ( IsNoclip )
		{
			_wasNoclip = true;
			ResetFallTracking();
			Controller.UseInputControls = false;
			Controller.WishVelocity = Vector3.Zero;
			if ( Controller.ColliderObject.IsValid() && Controller.ColliderObject.Enabled )
				Controller.ColliderObject.Enabled = false;
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.MotionEnabled = false;
				Controller.Body.Gravity = false;
				Controller.Body.Velocity = Vector3.Zero;
			}
			if ( Networking.IsHost )
			{
				SyncedOnGround = false;
				SyncedSwimming = false;
			}
			return;
		}
		if ( _wasNoclip )
		{
			_wasNoclip = false;
			_noclipGraceUntil = Time.Now + 0.75f;
			ResetFallTracking();
			bool restoreSolid = !(Fake.IsValid() && Fake.IsFaked && !ZConVars.RagdollCombat);
			if ( restoreSolid )
			{
				if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = true;
				if ( Controller.Body.IsValid() )
				{
					Controller.Body.MotionEnabled = true;
					Controller.Body.Gravity = true;
					Controller.Body.Velocity = Vector3.Zero;
				}
				Controller.UseInputControls = !IsBot;
			}
		}
		if ( Time.Now < _noclipGraceUntil )
		{
			ResetFallTracking();
		}

		// Defense-in-depth void-fall recovery (never drop infinitely if physics ever glitches)
		if ( IsLocalHuman && WorldPosition.z < -2500f )
		{
			var loader = ZMapLoader.FindOrCreate( Scene );
			var fallbackSp = Scene.GetAllComponents<ZSpawnPoint>().FirstOrDefault( s => s.IsValid() && s.Active && s.Kind == ZSpawnKind.Player )
				?? Scene.GetAllComponents<ZSpawnPoint>().FirstOrDefault( s => s.IsValid() && s.Active );
			if ( fallbackSp.IsValid() )
			{
				WorldPosition = fallbackSp.WorldPosition + Vector3.Up * 8f;
				if ( Controller.Body.IsValid() ) Controller.Body.Velocity = Vector3.Zero;
				ResetFallTracking();
				Transform.ClearInterpolation();
			}
			else if ( loader.IsValid() && loader.TrySnapToSolidFloor( Vector3.Zero, out var g0, upProbe: 512f, downDist: 2048f ) )
			{
				WorldPosition = g0;
				if ( Controller.Body.IsValid() ) Controller.Body.Velocity = Vector3.Zero;
				ResetFallTracking();
				Transform.ClearInterpolation();
			}
		}

		bool faked = Fake.IsValid() && Fake.IsFaked;
		if ( faked && !ZConVars.RagdollCombat )
		{
			_wasFakedMove = true;
			ResetFallTracking();
			_airForcedDuck = false;
			_isGrappling = false;
			_kickActive = false;
			if ( Networking.IsHost )
			{
				if ( IsSprintingInput ) IsSprintingInput = false;
				if ( IsCrouching ) IsCrouching = false;
				if ( SyncedOnGround ) SyncedOnGround = false;
				if ( SyncedSwimming ) SyncedSwimming = false;
			}
			else if ( IsLocalHuman )
			{
				if ( Controller.ColliderObject.IsValid() && Controller.ColliderObject.Enabled )
					Controller.ColliderObject.Enabled = false;
				if ( Controller.Body.IsValid() )
				{
					Controller.Body.MotionEnabled = false;
					Controller.Body.Velocity = Vector3.Zero;
				}
				Controller.UseInputControls = false;
				var ragPos = Fake.GetPelvisPosition();
				if ( ZFakeRagdoll.IsFinite( ragPos ) && ragPos.LengthSquared > 1f )
				{
					WorldPosition = ragPos;
					Transform.ClearInterpolation();
				}
			}
			if ( (IsLocalHuman || (Networking.IsHost && IsBot)) && SyncedVelocity != Vector3.Zero )
				SyncedVelocity = Vector3.Zero;
			if ( IsLocalHuman )
			{
				// Shift is left-hand grab in fake, not hold-breath; release any pre-fake breath hold unless standalone HoldBreath is held
				bool wantFakeBreath = !KeyboardModalOpen && (StandaloneHoldBreath || ZKeybinds.Down( "HoldBreath" ));
				if ( wantFakeBreath && !Organism.HoldingBreath && Organism.Stamina >= 90f && Organism.O2 > 12f && Organism.O2Regen > 0f && Time.Now - _lastBreathRpcTime >= 0.1f )
				{
					_lastBreathRpcTime = Time.Now;
					RequestToggleHoldBreathRpc( true );
				}
				else if ( !wantFakeBreath && Organism.HoldingBreath && Time.Now - _lastBreathRpcTime >= 0.1f )
				{
					_lastBreathRpcTime = Time.Now;
					RequestToggleHoldBreathRpc( false );
				}
			}
			return;
		}
		if ( _wasFakedMove )
		{
			_wasFakedMove = false;
			if ( !Networking.IsHost && IsLocalHuman )
				SetStandingVisible( true );
		}

		float dt = Time.Delta;
		bool onGround = Controller.IsOnGround;

		// Apply deferred forceDuck cleanly inside FixedUpdate (never mid-render-frame in PreInput)
		if ( IsLocalHuman && _pendingForceDuck && !Controller.IsDucking )
			Controller.UpdateDucking( true );

		// Clamp s&box PlayerController's +36u airborne duck teleport to authentic Source-1 +18u crouch-tuck
		// and guard against CTRL+SPACE Rubikon depenetration / stacked-jump upward velocity spikes.
		bool duckingNow = Controller.IsDucking;
		if ( duckingNow != _prevFixedDucking )
		{
			_lastDuckTransitionAt = Time.Now;
			if ( (IsLocalHuman || (Networking.IsHost && IsBot)) && !_prevFixedDucking && duckingNow && !onGround && !Controller.IsSwimming && !Controller.IsClimbing && _hasPrevFixedPos )
			{
				float dz = WorldPosition.z - _prevFixedPos.z;
				if ( dz > 20f )
				{
					float pullDown = MathF.Min( dz - 18f, 18f );
					var gtr = IgnoreSelf( Scene.Trace.Ray( WorldPosition + Vector3.Up * 4f, WorldPosition - Vector3.Up * (pullDown + 2f) ) )
						.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
					WorldPosition = gtr.Hit
						? gtr.HitPosition + Vector3.Up * 0.5f
						: WorldPosition - Vector3.Up * pullDown;
					Transform.ClearInterpolation();
				}
			}
			_prevFixedDucking = duckingNow;
		}

		if ( (IsLocalHuman || (Networking.IsHost && IsBot)) && Controller.Body.IsValid()
			&& !Controller.IsClimbing && !Controller.IsSwimming && !_isGrappling && Time.Now > _externalKnockbackUntil )
		{
			var bVel = Controller.Body.Velocity;
			bool inJumpOrDuckWindow = (Time.Now - _lastNormalJumpAt <= 0.45f) || (Time.Now - _lastDuckTransitionAt <= 0.25f);
			if ( inJumpOrDuckWindow )
			{
				float maxJumpZ = MathF.Max( _normalJumpMaxZ, MathF.Max( Controller.JumpSpeed, 10f ) * 1.12f );
				if ( bVel.z > maxJumpZ )
					Controller.Body.Velocity = bVel.WithZ( maxJumpZ );
			}
			else
			{
				float maxSafeZ = MathF.Max( Controller.JumpSpeed * 2.2f, 520f );
				if ( bVel.z > maxSafeZ )
					Controller.Body.Velocity = bVel.WithZ( maxSafeZ );
			}
		}
		_prevFixedPos = WorldPosition;
		_hasPrevFixedPos = true;

		var vel = Controller.Velocity;
		var flatVel = vel.WithZ( 0f );
		float spd = flatVel.Length;
		if ( Controller.IsSwimming || Controller.IsClimbing )
			ResetFallTracking();

		// Top-of-ladder hull catch (sh_ladderfix.lua:1-67) — owner/host-bot only so non-host clients never mutate remote proxy positions
		if ( (IsLocalHuman || (Networking.IsHost && IsBot)) && !onGround && !Controller.IsClimbing && !(IsLocalHuman && Input.Down( "Jump" )) && !NetInputJump )
		{
			if ( flatVel.LengthSquared > 1f && vel.z <= 0f && vel.z >= -50f )
			{
				var wishDir = flatVel.Normal;
				var hullBox = new BBox( new Vector3( -10f, -10f, 0f ), new Vector3( 10f, 10f, 1f ) );
				var fwdTr = IgnoreSelf( Scene.Trace.Box( hullBox, WorldPosition + Vector3.Up * 2f, WorldPosition + Vector3.Up * 2f + wishDir * 1f ) )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				if ( !fwdTr.Hit )
				{
					var backTr = IgnoreSelf( Scene.Trace.Box( hullBox, WorldPosition + Vector3.Down * 6f, WorldPosition + Vector3.Down * 6f - wishDir * 24f ) )
						.WithTag( "ladder" ).Run();
					if ( backTr.Hit && backTr.Normal.z < 0.99f )
					{
						WorldPosition = backTr.HitPosition + backTr.Normal * 10f;
						if ( Controller.Body.IsValid() ) Controller.Body.Velocity = Controller.Body.Velocity.WithZ( 0f );
					}
				}
			}
		}

		// Bipod resting tether & gentle pivot pull (homigrad_base/shared.lua:2720-2773)
		if ( Networking.IsHost && IsRestingBipod )
		{
			float dist = WorldPosition.Distance( RestPosition );
			if ( dist > 128f )
				IsRestingBipod = false;
			else
			{
				if ( dist > 45f && Controller.Body.IsValid() )
				{
					var toPivot = (RestPosition - WorldPosition).WithZ( 0f );
					if ( toPivot.LengthSquared > 1f )
						Controller.Body.Velocity += toPivot.Normal * (dist - 45f) * 3f * dt;
				}
				if ( SyncedEyeAngles.pitch < -10f || RestPosition.z < WorldPosition.z + 30f )
					Controller.UpdateDucking( true );
			}
		}

		// Host 3-stage leg kick callbacks (sv_legkick.lua:30-210)
		if ( Networking.IsHost && _kickActive )
			TickHostLegKick();

		// Ladder climb footsteps (sh_footsteps.lua)
		if ( Controller.IsClimbing && MathF.Abs( vel.z ) > 15f )
		{
			_ladderStepDist += MathF.Abs( vel.z ) * dt;
			if ( _ladderStepDist >= 32f )
			{
				_ladderStepDist = 0f;
				_leftStep = !_leftStep;
				if ( Networking.IsHost )
					BroadcastFootstepRpc( MathF.Abs( vel.z ), "ladder", Armor?.Torso is not null, _leftStep, false );
			}
		}

		// Footsteps: exact sh_footsteps.lua cadence + ALWAYS-applied vest rattle + class audio + Huntsman prints
		if ( onGround && spd > 22f )
		{
			_artificerAirJumped = false;
			bool sprintKey = IsLocalHuman ? Input.Down( "Run" ) : NetInputRun;
			bool isFurryQuad = PlayerClass == ZPlayerClassId.Furry && sprintKey && (IsLocalHuman ? Input.Down( "Walk" ) : NetInputWalk)
				&& (IsLocalHuman ? !Input.Down( "Backward" ) : NetInputMove.x >= 0f)
				&& Inventory?.ActiveWeaponId == "weapon_hands_sh";
			float cadence = (isFurryQuad ? 0.4f : 0.7f) * (sprintKey ? 1.5f : 1f) * (100f / MathF.Max( spd, sprintKey ? 200f : 150f ));

			if ( Time.Now >= _lastStepTime )
			{
				_lastStepTime = Time.Now + cadence;
				_leftStep = !_leftStep;
				_stepCount++;
				float footCl = _leftStep ? 1f : -1f;

				if ( Networking.IsHost )
				{
					float legPain = MathF.Max( Organism.LLeg - 0.75f, 0f ) + MathF.Max( Organism.RLeg - 0.75f, 0f );
					if ( legPain > 0f ) Organism.PainAdd += legPain;
					bool quiet = IsCrouching || (IsLocalHuman ? Input.Down( "Walk" ) : NetInputWalk);
					bool hasTorsoArmor = Armor?.Torso is not null;
					bool classAlwaysAudible = PlayerClass is ZPlayerClassId.Combine or ZPlayerClassId.Metrocop;
					// Emit vest gear rattle & Combine/Metrocop gear even when crouched/slow-walking (sh_footsteps.lua:54-61)
					if ( !quiet || hasTorsoArmor || classAlwaysAudible )
					{
						string surfName = Controller.GroundSurface?.ResourceName?.ToLowerInvariant() ?? "concrete";
						BroadcastFootstepRpc( spd, surfName, hasTorsoArmor, _leftStep, quiet );
					}
					// Networked Huntsman footprints (sv_professions_abilities.lua:18-47 — all steps, excludes walker locally)
					if ( _stepCount % 2 == 0 )
					{
						var ftr = IgnoreSelf( Scene.Trace.Ray( WorldPosition + Vector3.Up * 2f, WorldPosition + Vector3.Down * 10f ) )
							.WithoutTags( "player", "ragdoll", "trigger", "effect", "pickup" ).Run();
						if ( ftr.Hit )
						{
							var fpPos = ftr.HitPosition + ftr.Normal * 0.5f;
							BroadcastFootprintRpc( fpPos, flatVel.Normal, ftr.Normal, ComputeFootprintColor() );
						}
					}
				}

				// Exact sh_footsteps.lua:41-46 ViewPunch (always applied on every step, including healthy!)
				if ( IsLocalHuman )
				{
					float mul = spd / 300f * MathF.Max( (350f - _moveSpeed) / 50f, 0.4f );
					bool coolHealthy = ZConVars.CoolCamera && (Organism.RLeg + Organism.LLeg) < 0.2f;
					float mul2 = (Organism.LLeg * 3f + 1f) * (Organism.RLeg * 3f + 1f) * (coolHealthy ? 1.5f : 0.5f);
					float pitch = (ZConVars.GoProMode && ZConVars.AllowGoPro ? 5f : 1f) * (spd / 200f) * MathF.Max( (200f - _moveSpeed) / 50f, 1f ) * mul2;
					AddCameraPunch( new Angles( pitch, footCl * mul * mul2, footCl * mul * mul2 ) * (0.25f * VisualEffectStrengthMul) );
				}
			}
		}

		// Local CP_detectland (sh_viewpunch.lua:261-277) + high-speed fall wind shake
		if ( IsLocalHuman )
		{
			if ( !_prevOnGround && onGround && _prevDownSpeed > 0f )
			{
				float p = Math.Clamp( _prevDownSpeed / 100f, 0f, 20f ) * VisualEffectStrengthMul;
				AddCameraPunch( new Angles( p * 0.8f, 0f, 0f ) );
				AddGunPunch( new Angles( p * 1.5f, 0f, 0f ) );
			}
			if ( !onGround && -vel.z > 700f )
			{
				float v = (1f - (-vel.z) / 500f) * VisualEffectStrengthMul;
				SetViewPunchAngles( ZMath.AngleRand( v, -v ) );
			}
			_prevOnGround = onGround;
			_prevDownSpeed = -vel.z;
		}

		// Owner (and Host for bots) syncs authoritative movement velocity cleanly to all remote peers (eliminates walk-in-place)
		if ( IsLocalHuman || (Networking.IsHost && IsBot) )
		{
			var authVel = Controller.IsValid() ? Controller.Velocity : Vector3.Zero;
			if ( authVel.WithZ( 0f ).LengthSquared < 9f && MathF.Abs( authVel.z ) < 4f )
				authVel = Vector3.Zero;
			if ( (authVel - SyncedVelocity).LengthSquared > 9f || (authVel == Vector3.Zero && SyncedVelocity != Vector3.Zero) )
				SyncedVelocity = authVel;
		}

		// Non-host human client reports exact local (duck, onGround, swimming, climbing, landing fall speed) through the unified input packet
		if ( !Networking.IsHost && IsLocalHuman )
		{
			bool curSwim = Controller.IsSwimming;
			bool curClimb = Controller.IsClimbing;
			_pendingLocoDuck = duckingNow;
			_pendingLocoGround = onGround;
			_pendingLocoSwim = curSwim;
			_pendingLocoClimb = curClimb;
			if ( !onGround && !curSwim && !curClimb && !IsNoclip && Time.Now >= _noclipGraceUntil )
			{
				float curDown = MathF.Max( -vel.z, Controller.Body.IsValid() ? -Controller.Body.Velocity.z : 0f );
				_localAirborneFallSpeed = MathF.Max( _localAirborneFallSpeed, curDown );
			}
			else if ( curSwim || curClimb || IsNoclip || Time.Now < _noclipGraceUntil )
			{
				_localAirborneFallSpeed = 0f;
			}
			if ( !_hasSentClientLocoState || duckingNow != _sentClientDucking || onGround != _sentClientOnGround || curSwim != _sentClientSwimming || curClimb != _sentClientClimbing )
			{
				float reportFall = (_hasSentClientLocoState && !_sentClientOnGround && onGround && !curSwim && !curClimb && Time.Now >= _noclipGraceUntil)
					? _localAirborneFallSpeed
					: 0f;
				if ( onGround ) _localAirborneFallSpeed = 0f;
				_hasSentClientLocoState = true;
				_sentClientDucking = duckingNow;
				_sentClientOnGround = onGround;
				_sentClientSwimming = curSwim;
				_sentClientClimbing = curClimb;
				if ( reportFall > 0f )
					_pendingLandFallSpeed = MathF.Max( _pendingLandFallSpeed, reportFall );
				_inputLocoDirty = true;
			}
		}

		if ( Networking.IsHost )
			Server_TickHostMovementConsequences( dt, vel, flatVel, spd, onGround );
		if ( IsLocalHuman )
		{
			if ( !onGround && Input.Pressed( "Jump" ) && !_artificerAirJumped && PlayerClass == ZPlayerClassId.Slugcat && SlugcatVariant == 1 )
			{
				_artificerAirJumped = true;
				RequestArtificerBlastJumpRpc();
			}

			// Hold Breath while ADS + Shift OR standalone HoldBreath key / hmcd_holdbreath (sv_lungs.lua:93-125)
			bool wantHoldBreath = !KeyboardModalOpen
				&& (StandaloneHoldBreath || ZKeybinds.Down( "HoldBreath" ) || (EffectiveAiming && Input.Down( "Run" ) && !IsSprintingInput));
			if ( wantHoldBreath && !Organism.HoldingBreath && Organism.Stamina >= 90f && Organism.O2 > 12f && Organism.O2Regen > 0f && Time.Now - _lastBreathRpcTime >= 0.1f )
			{
				_lastBreathRpcTime = Time.Now;
				RequestToggleHoldBreathRpc( true );
			}
			else if ( !wantHoldBreath && Organism.HoldingBreath && Time.Now - _lastBreathRpcTime >= 0.1f )
			{
				_lastBreathRpcTime = Time.Now;
				RequestToggleHoldBreathRpc( false );
			}
		}
	}

	private Color ComputeFootprintColor()
	{
		if ( PlayerData.IsValid() && PlayerData.NameColor != Color.White && PlayerData.NameColor.a > 0.1f )
			return PlayerData.NameColor;
		int h = Math.Abs( (RpName ?? GameObject.Id.ToString()).GetHashCode() );
		float hue = (h % 360);
		return new ColorHsv( hue, 0.78f, 0.95f ).ToColor();
	}

	[Rpc.Broadcast]
	private void BroadcastFootprintRpc( Vector3 pos, Vector3 dir, Vector3 normal, Color tint )
	{
		if ( Application.IsDedicatedServer || IsLocalHuman ) return;
		if ( ZPlayer.Local?.PlayerData?.Profession != ZProfession.Huntsman ) return;
		ZBloodSystem.SpawnFootprint( Scene, pos, dir, normal, tint );
	}

	[Rpc.Broadcast]
	private void BroadcastBoulderImpactRpc( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		int idx = Game.Random.Int( 1, 4 );
		if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/physics/concrete/boulder_impact_hard{idx}.wav.vsnd", pos, 0.9f, Game.Random.Float( 0.92f, 1.06f ) ) )
			ZMath.PlaySound3D( ZSounds.MeleeConcrete, pos, 0.9f );
	}

	[Rpc.Broadcast]
	private void BroadcastFallImpactRpc( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		ZMath.PlaySound3D( ZSounds.RagdollFall, pos, 0.9f );
	}

	[Rpc.Broadcast]
	private void BroadcastLandingRpc( float fallSpeed, string surfName, bool hasTorsoArmor )
	{
		if ( Application.IsDedicatedServer ) return;
		float vol = Math.Clamp( ZMath.Remap( fallSpeed, 120f, 560f, 0.25f, 0.85f ), 0.25f, 0.85f );
		PlayZCityFootstepAudio( Math.Clamp( fallSpeed * 0.6f, 120f, 320f ), surfName, false, quiet: false, volOverride: vol );
		if ( hasTorsoArmor )
			ZGModContent.PlayRandomMountedSound( ZGModAssets.RifleSpins, WorldPosition + Vector3.Up * 44f, Math.Clamp( fallSpeed / 300f, 0.2f, 0.89f ), Game.Random.Float( 0.92f, 1.06f ) );
	}

	[Rpc.Broadcast]
	private void BroadcastJumpTakeoffRpc( string surfName, bool hasTorsoArmor )
	{
		if ( Application.IsDedicatedServer ) return;
		PlayZCityFootstepAudio( 180f, surfName, _leftStep, quiet: false, volOverride: 0.42f );
		if ( hasTorsoArmor )
			ZGModContent.PlayRandomMountedSound( ZGModAssets.RifleSpins, WorldPosition + Vector3.Up * 44f, 0.45f, Game.Random.Float( 0.95f, 1.08f ) );
		else
			ZGModContent.PlayRandomMountedSound( ZGModAssets.ClothesFoley, WorldPosition + Vector3.Up * 38f, 0.22f, Game.Random.Float( 0.95f, 1.08f ) );
	}

	[Rpc.Broadcast]
	private void BroadcastFootstepRpc( float spd, string surfName, bool hasTorsoArmor, bool leftFoot, bool quiet )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( hasTorsoArmor )
			ZGModContent.PlayRandomMountedSound( ZGModAssets.RifleSpins, WorldPosition + Vector3.Up * 44f, Math.Clamp( spd / 100f, 0.08f, 0.89f ), Game.Random.Float( 0.92f, 1.08f ) );
		PlayZCityFootstepAudio( spd, surfName, leftFoot, quiet );
	}

	private void PlayZCityFootstepAudio( float spd, string surfName = null, bool leftFoot = false, bool quiet = false, float? volOverride = null )
	{
		float pitch = Game.Random.Float( 0.95f, 1.05f );
		float vol = volOverride ?? Math.Clamp( spd / 280f * 0.55f + 0.18f, 0.18f, 0.72f );
		surfName ??= Controller?.GroundSurface?.ResourceName?.ToLowerInvariant() ?? "concrete";

		// Class-specific footsteps (sh_footsteps.lua:58-72, playerclass/classes/*)
		if ( PlayerClass == ZPlayerClassId.Combine )
		{
			float gVol = quiet ? 0.28f : 0.7f;
			ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/npc/combine_soldier/gear{Game.Random.Int( 1, 6 )}.wav.vsnd", WorldPosition, gVol, Game.Random.Float( 0.92f, 1.08f ) );
			if ( quiet ) return;
		}
		else if ( PlayerClass == ZPlayerClassId.Metrocop )
		{
			float gVol = quiet ? 0.28f : 0.7f;
			ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/npc/metropolice/gear{Game.Random.Int( 1, 6 )}.wav.vsnd", WorldPosition, gVol, Game.Random.Float( 0.92f, 1.08f ) );
			if ( quiet ) return;
		}
		else if ( quiet )
		{
			return;
		}

		if ( PlayerClass == ZPlayerClassId.Furry )
		{
			string fp = $"mount://gmod/sound/zbattle/footstep/hardbarefoot{Game.Random.Int( 1, 5 )}.ogg.vsnd";
			if ( ZGModContent.TryPlayMountedSound( fp, WorldPosition, vol, pitch ) ) return;
		}
		else if ( PlayerClass == ZPlayerClassId.HeadcrabZombie )
		{
			string zfp = Game.Random.Int( 0, 1 ) == 0
				? $"mount://gmod/sound/npc/zombie/foot_slide{Game.Random.Int( 1, 3 )}.wav.vsnd"
				: $"mount://gmod/sound/npc/zombie/foot{Game.Random.Int( 1, 3 )}.wav.vsnd";
			if ( ZGModContent.TryPlayMountedSound( zfp, WorldPosition, MathF.Min( vol, 0.55f ), pitch ) ) return;
		}
		else if ( PlayerClass == ZPlayerClassId.Terrorist )
		{
			// Heavy boot bass accent using verified mounted military footsteps (replaced non-existent homigrad/.../bass_01..09.wav)
			ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/zcitysnd/player/footsteps_military/concrete{Game.Random.Int( 1, 11 )}.wav.vsnd", WorldPosition, vol * 0.42f, pitch * 0.88f );
		}

		if ( surfName == "ladder" )
		{
			if ( ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/player/footsteps/ladder{Game.Random.Int( 1, 4 )}.wav.vsnd", WorldPosition, vol, pitch ) ) return;
			Controller?.PlayFootstepSound( WorldPosition, vol, leftFoot ? 0 : 1 );
			return;
		}

		bool swimmingNow = IsLocalHuman ? (Controller?.IsSwimming == true) : SyncedSwimming;
		(string kind, int zcMax, int hl2Max) = surfName switch
		{
			var s when s.Contains( "wood" ) => ("wood", 11, 4),
			var s when s.Contains( "grate" ) => ("metalgrate", 11, 4),
			var s when s.Contains( "chainlink" ) || s.Contains( "fence" ) => ("chainlink", 11, 4),
			var s when s.Contains( "duct" ) || s.Contains( "vent" ) => ("duct", 11, 4),
			var s when s.Contains( "metal" ) => ("metal", 11, 4),
			var s when s.Contains( "grass" ) => ("grass", 11, 4),
			var s when s.Contains( "mud" ) => ("mud", 11, 4),
			var s when s.Contains( "sand" ) => ("sand", 11, 4),
			var s when s.Contains( "snow" ) => ("snow", 0, 6),
			var s when s.Contains( "dirt" ) => ("dirt", 11, 4),
			var s when s.Contains( "tile" ) || s.Contains( "glass" ) => ("tile", 11, 4),
			var s when s.Contains( "water" ) || s.Contains( "slosh" ) => (swimmingNow ? "wade" : "slosh", swimmingNow ? 8 : 11, swimmingNow ? 8 : 4),
			var s when s.Contains( "gravel" ) => ("gravel", 11, 4),
			_ => ("concrete", 11, 4)
		};

		bool isMil = PlayerClass is ZPlayerClassId.SWAT or ZPlayerClassId.NationalGuard or ZPlayerClassId.CommanderForces;
		if ( isMil && zcMax > 0 )
		{
			// Military chainlink only has 1..8; military wade5..8 are MS-ADPCM (clamp to clean 16-bit PCM wade1..4)
			int milMax = kind == "wade" ? 4 : (kind == "chainlink" ? 8 : zcMax);
			int milIdx = Game.Random.Int( 1, milMax );
			string mil = $"mount://gmod/sound/zcitysnd/player/footsteps_military/{kind}{milIdx}.wav.vsnd";
			if ( ZGModContent.TryPlayMountedSound( mil, WorldPosition, vol, pitch ) ) return;
		}
		if ( PlayerClass != ZPlayerClassId.Gordon && zcMax > 0 )
		{
			int zcIdx = Game.Random.Int( 1, zcMax );
			string zc = $"mount://gmod/sound/zcitysnd/player/footsteps/{kind}{zcIdx}.wav.vsnd";
			if ( ZGModContent.TryPlayMountedSound( zc, WorldPosition, vol, pitch ) ) return;
		}
		int hl2Idx = Game.Random.Int( 1, Math.Max( hl2Max, 1 ) );
		string hl2 = $"mount://gmod/sound/player/footsteps/{kind}{hl2Idx}.wav.vsnd";
		if ( ZGModContent.TryPlayMountedSound( hl2, WorldPosition, vol, pitch ) ) return;
		Controller?.PlayFootstepSound( WorldPosition, vol, leftFoot ? 0 : 1 );
	}

	[Rpc.Host]
	private void NotifyJumpPressedRpc()
	{
		Server_NotifyJumpPressed();
	}

	[Rpc.Host]
	private void RequestJumpStaminaRpc( float cost )
	{
		Server_RequestJumpStamina( cost );
	}

	[Rpc.Host]
	private void RequestArtificerBlastJumpRpc()
	{
		Server_RequestArtificerBlastJump();
	}

	[Rpc.Host]
	private void RequestToggleHoldBreathRpc( bool hold )
	{
		Server_RequestToggleHoldBreath( hold );
	}
}

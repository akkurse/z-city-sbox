namespace ZCity;

public sealed partial class ZPlayer
{
	public void HostToggleNoclip()
	{
		if ( !Networking.IsHost ) return;
		if ( !Organism.IsValid() || !Organism.Alive ) return;
		IsNoclip = !IsNoclip;
		if ( IsNoclip )
		{
			if ( Fake.IsValid() && Fake.IsFaked )
				Fake.TryExitFake( forced: true );
			ChatNotice( "NOCLIP ON · [Shift] Fast · [Alt] Slow · [Space] Up · [Ctrl] Down", ZNotifyTone.Good );
		}
		else
		{
			ChatNotice( "NOCLIP OFF", ZNotifyTone.Info );
		}
	}

	private void Server_RequestToggleNoclip()
	{
		if ( !ZGameManager.Current.IsValid() || !ZGameManager.Current.IsAdminCaller() ) return;
		if ( Rpc.Caller is not null && Network.Owner is not null && Rpc.Caller != Network.Owner ) return;
		HostToggleNoclip();
	}

	private void Server_SyncClientLocomotionState( bool isDucking, bool onGround, bool isSwimming, bool isClimbing = false, float landFallSpeed = 0f )
	{
		if ( !Networking.IsHost ) return;
		if ( Rpc.Caller is not null && Network.Owner is not null && Rpc.Caller != Network.Owner ) return;
		_hasClientLocoReport = true;
		_clientReportedDucking = isDucking;
		_clientReportedOnGround = onGround;
		_clientReportedSwimming = isSwimming;
		_clientReportedClimbing = isClimbing;
		if ( isSwimming || isClimbing )
		{
			_clientReportedLandFallSpeed = 0f;
			_airborneFallSpeed = 0f;
			_wasHostAirborne = false;
			_hasHostGroundZ = false;
		}
		else if ( !onGround )
		{
			_airbornePeakZ = _wasHostAirborne ? MathF.Max( _airbornePeakZ, WorldPosition.z ) : WorldPosition.z;
			_wasHostAirborne = true;
		}
		else if ( float.IsFinite( landFallSpeed ) && landFallSpeed > 0f )
		{
			_clientReportedLandFallSpeed = MathF.Max( _clientReportedLandFallSpeed, Math.Clamp( landFallSpeed, 0f, 6000f ) );
		}
	}

	// 3-stage authentic sv_legkick.lua host state
	private bool _kickActive;
	private float _kickStartTime;
	private float _kickSpeedMul = 1f;
	private int _kickStage;
	private bool _kickCurbstomp;
	private bool _kickWasCrouched;

	private bool _hostPrevOnGround = true;
	private float _lastWallSlamAt = -10f;
	private float _nextGrappleTime;
	private Vector3 _grappleTarget;


	private void Server_TickHostMovementConsequences( float dt, Vector3 vel, Vector3 flatVel, float spd, bool onGround )
	{
		if ( !IsLocalHuman ) StepZCityInertia( dt, isClient: false );

			bool unfaking = Fake.IsValid() && Fake.UnfakeStartTime > 0f && Time.Now - Fake.UnfakeStartTime < 0.5f;
			bool remoteClient = !IsLocalHuman && !IsBot;
			bool effDuck = remoteClient ? (_hasClientLocoReport ? _clientReportedDucking : (Controller.IsDucking || NetInputDuck)) : Controller.IsDucking;
			bool effGround = remoteClient && _hasClientLocoReport ? _clientReportedOnGround : onGround;
			bool effSwim = remoteClient && _hasClientLocoReport ? _clientReportedSwimming : Controller.IsSwimming;
			bool effClimb = remoteClient && _hasClientLocoReport ? _clientReportedClimbing : Controller.IsClimbing;
			var effVel = remoteClient ? SyncedVelocity : vel;
			var effFlatVel = effVel.WithZ( 0f );
			float effSpd = effFlatVel.Length;
			bool nextCrouch = effDuck || unfaking;
			if ( IsCrouching != nextCrouch ) IsCrouching = nextCrouch;
			if ( SyncedOnGround != effGround ) SyncedOnGround = effGround;
			if ( SyncedSwimming != effSwim ) SyncedSwimming = effSwim;
			bool aimingHost = IsAiming && (Inventory?.ActiveDef?.IsFirearm ?? false);
			bool movingFwd = NetInputMove.x > 0.1f;
			bool runninHost = NetInputRun && movingFwd && !IsCrouching && !aimingHost;
			if ( ZConVars.InfStamina || Organism.Stamina >= 35f ) _sprintExhausted = false;
			else if ( Organism.Stamina <= 20f ) _sprintExhausted = true;
			bool nextSprint = runninHost && !_sprintExhausted && Organism.Stamina > 20f;
			if ( IsSprintingInput != nextSprint ) IsSprintingInput = nextSprint;

			// Sprint pain on broken/dislocated legs or pelvis (sh_inertia.lua:410-424 — runs even at low stamina!)
			if ( effSpd > 5f && runninHost )
			{
				float crouchMul = IsCrouching ? 0.01f : 1f;
				float mul = dt * Math.Clamp( effSpd / 200f, 0.5f, 1f ) * 5f * crouchMul;
				if ( Organism.LLeg >= 1f || Organism.LLegDislocation ) Organism.PainAdd += mul;
				if ( Organism.RLeg >= 1f || Organism.RLegDislocation ) Organism.PainAdd += mul;
				if ( Organism.Pelvis >= 1f ) Organism.PainAdd += mul;
			}

			// High-speed fall adrenaline (> 1000 HU/s) (sv_util.lua:1729-1748)
			if ( !effGround && effVel.Length > 1000f && Organism.Adrenaline < 2.5f )
				Organism.Adrenaline = MathF.Min( Organism.Adrenaline + 0.02f, 2.5f );

			// Dive jump (hg_divejump, sh_inertia.lua:489-500)
			if ( !IsLocalHuman && NetInputDuck && !_prevNetDuck ) _lastDuckPressTime = Time.Now;
			_prevNetDuck = NetInputDuck;
			if ( ZConVars.DiveJump && effGround && MathF.Abs( _lastJumpPressTime - _lastDuckPressTime ) <= 0.1f && Time.Now - MathF.Max( _lastJumpPressTime, _lastDuckPressTime ) < 0.08f )
			{
				_lastJumpPressTime = -10f;
				var fwd = SyncedEyeAngles.ToRotation().Forward.WithZ( 0f );
				var force = (fwd.LengthSquared > 0.01f ? fwd.Normal : Vector3.Forward) * 400f;
				Fake?.QueueBoneForce( "ValveBiped.Bip01_Spine2", force * 24.363365f, 0.5f );
				Fake?.EnterFake( false );
			}

			// High-speed 3D wall slam knockdown (> 750 HU/s, 100 HU) + Berserk crater shockwave (sv_util.lua:1042-1078)
			float spd3D = effVel.Length;
			if ( spd3D > 750f && !Organism.NoradrenalineActive && Time.Now - _lastWallSlamAt > 0.35f )
			{
				var vDir = effVel / spd3D;
				var slamStart = WorldPosition + Vector3.Up * 36f;
				var wtr = IgnoreSelf( Scene.Trace.Ray( slamStart, slamStart + vDir * 100f ) )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				if ( wtr.Hit )
				{
					_lastWallSlamAt = Time.Now;
					if ( Organism.BerserkActive )
					{
						BroadcastBoulderImpactRpc( wtr.HitPosition );
						float blastR = spd3D / 7f;
						float blastRSq = blastR * blastR;
						var players = GetAllInScene( Scene );
						for ( int i = 0; i < players.Count; i++ )
						{
							var otherPly = players[i];
							if ( !otherPly.IsValid() || otherPly == this || !otherPly.Organism.IsValid() || !otherPly.Organism.Alive ) continue;
							if ( otherPly.WorldPosition.DistanceSquared( wtr.HitPosition ) <= blastRSq && otherPly.Controller?.Body.IsValid() == true )
								otherPly.Controller.Body.Velocity += wtr.Normal * (spd3D / 5f) + Vector3.Up * 120f;
						}
						foreach ( var rb in Scene.GetAllComponents<Rigidbody>() )
						{
							if ( !rb.IsValid() || rb.PhysicsBody is null || rb.GameObject.Tags.Has( "player" ) ) continue;
							if ( rb.WorldPosition.DistanceSquared( wtr.HitPosition ) <= blastRSq )
								rb.PhysicsBody.Velocity += wtr.Normal * (spd3D * 2f / 5f);
						}
					}
					else
					{
						Fake?.EnterFake( true );
					}
				}
			}

			// Slippery surface check: friction < 0.2 & vel > 200 & (rand(150)==1 or cosine <= 0.99) (sh_inertia.lua:454-486)
			var curEyeFwd = SyncedEyeAngles.ToRotation().Forward;
			float cosine = Vector3.Dot( curEyeFwd, _prevSlipEyeAngles.ToRotation().Forward );
			_prevSlipEyeAngles = SyncedEyeAngles;
			if ( onGround && spd > 200f && (Game.Random.Int( 1, 150 ) == 1 || cosine <= 0.99f) )
			{
				var gtr = IgnoreSelf( Scene.Trace.Ray( WorldPosition + Vector3.Up * 2f, WorldPosition + Vector3.Down * 4f ) ).Run();
				if ( gtr.Hit && gtr.Surface is not null && gtr.Surface.Friction > 0.001f && gtr.Surface.Friction < 0.2f )
				{
					var force = flatVel.Normal * 150f;
					Fake?.QueueBoneForce( "ValveBiped.Bip01_Spine2", -force * 5f * 24.363365f, 0.5f );
					Fake?.QueueBoneForce( "ValveBiped.Bip01_L_Calf", (force * 5f - Vector3.Up * 2f) * 4.980968f, 0.5f );
					Fake?.QueueBoneForce( "ValveBiped.Bip01_R_Calf", (force * 5f - Vector3.Up * 2f) * 4.958090f, 0.5f );
					Organism.StunPlayer( 1f );
					Fake?.EnterFake( true );
				}
			}

			// Slugcat Saint tongue grapple (Alt / Walk, 1000u range, +600 up vel)
			if ( PlayerClass == ZPlayerClassId.Slugcat && SlugcatVariant == 4 && Controller.Body.IsValid() )
			{
				if ( NetInputWalk && !_isGrappling && Time.Now >= _nextGrappleTime )
				{
					var eye = GetEyeTransform();
					var gtr = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 1000f ) )
						.WithoutTags( "effect", "trigger" ).Run();
					if ( gtr.Hit ) { _isGrappling = true; _grappleTarget = gtr.HitPosition; _nextGrappleTime = Time.Now + 0.35f; }
				}
				else if ( !NetInputWalk ) _isGrappling = false;

				if ( _isGrappling )
				{
					var pull = (_grappleTarget - WorldPosition).Normal;
					Controller.Body.Velocity += (pull * 900f + Vector3.Up * 600f) * dt;
					if ( !Application.IsDedicatedServer )
						DebugOverlay.Line( GetEyeTransform().Position, _grappleTarget, new Color( 0.95f, 0.45f, 0.55f, 0.95f ), 0f, overlay: false );
				}
			}

			// Fall damage, hg_fallonsideland, landing thud audio, goomba stomp & knockdown
			// Uses authoritative effGround/effSwim/effClimb/effVel + client-reported landing velocity so BOTH Host & Remote Clients take identical fall damage.
			bool landedNow = !_hostPrevOnGround && effGround;
			_hostPrevOnGround = effGround;

			if ( effSwim || effClimb || Time.Now < _noclipGraceUntil )
			{
				_airborneFallSpeed = 0f;
				_clientReportedLandFallSpeed = 0f;
				_wasHostAirborne = false;
				_hasHostGroundZ = false;
			}
			else if ( !effGround )
			{
				_airbornePeakZ = _wasHostAirborne ? MathF.Max( _airbornePeakZ, WorldPosition.z ) : WorldPosition.z;
				_wasHostAirborne = true;
				float downSpd = -effVel.z;
				if ( !remoteClient && Controller.Body.IsValid() )
					downSpd = MathF.Max( downSpd, -Controller.Body.Velocity.z );
				_airborneFallSpeed = MathF.Max( _airborneFallSpeed, downSpd );
			}
			else
			{
				float fall = _airborneFallSpeed;
				if ( remoteClient && _clientReportedLandFallSpeed > 0f )
				{
					float dropH = MathF.Max(
						_wasHostAirborne ? MathF.Max( 0f, _airbornePeakZ - WorldPosition.z ) : 0f,
						_hasHostGroundZ ? MathF.Max( 0f, _lastHostGroundZ - WorldPosition.z ) : 0f );
					float maxPlausible = MathF.Max( _airborneFallSpeed + 220f, dropH > 16f ? MathF.Sqrt( 2f * 600f * dropH ) * 1.25f + 160f : 0f );
					fall = MathF.Max( fall, MathF.Min( _clientReportedLandFallSpeed, maxPlausible ) );
				}
				_airborneFallSpeed = 0f;
				_clientReportedLandFallSpeed = 0f;
				_wasHostAirborne = false;
				_lastHostGroundZ = WorldPosition.z;
				_hasHostGroundZ = true;

				if ( landedNow && ZConVars.FallOnSideLand && effSpd > 200f )
				{
					var lookFlat = SyncedEyeAngles.ToRotation().Forward.WithZ( 0f ).Normal;
					if ( Vector3.Dot( lookFlat, effFlatVel.Normal ) < 0.8f )
						Fake?.EnterFake( true );
				}

				if ( fall > 120f )
				{
					bool isSuperMario = ZGameManager.Current?.ModeId == ZGameModeId.Homicide
						&& ZGameManager.Current.HomicideSubMode == ZHomicideSubMode.SuperMario;
					bool isSlugcat = PlayerClass == ZPlayerClassId.Slugcat;
					bool isGordon = PlayerClass == ZPlayerClassId.Gordon;

					float fallDmgMul = Math.Clamp( ZConVars.FallDamageMul, 0f, 5f );
					float safeSpeed = Math.Clamp( ZConVars.FallSafeSpeed, 200f, 1200f );
					if ( isSuperMario ) safeSpeed += 120f;
					if ( isGordon ) safeSpeed += 100f;
					float classDmgMul = isGordon ? 0.5f : 1f;
					float totalMul = fallDmgMul * classDmgMul;
					float excess = fall - safeSpeed;

					string landSurf = Controller.GroundSurface?.ResourceName?.ToLowerInvariant() ?? "concrete";
					// Play normal landing thud for safe drops, light bruises (<= safe + 100), or immune classes
					if ( excess <= 100f || totalMul <= 0.001f || Organism.BerserkActive || isSlugcat )
						BroadcastLandingRpc( fall, landSurf, Armor?.Torso is not null );

					if ( fall > 140f )
					{
						var str = IgnoreSelf( Scene.Trace.Sphere( 14f, WorldPosition + Vector3.Up * 6f, WorldPosition + Vector3.Down * 12f ) )
							.WithoutTags( "effect", "trigger", "pickup" ).Run();
						var stompTarget = str.GameObject?.GetComponentInParent<ZPlayer>();
						if ( stompTarget.IsValid() && stompTarget != this && !Organism.BerserkActive )
						{
							float req = PlayerClass == ZPlayerClassId.Furry ? 350f : (isSuperMario ? 140f : 250f);
							if ( fall > req )
							{
								stompTarget.Inventory?.DropActive( gentle: true );
								stompTarget.Organism?.LightStunPlayer( 2f );
								bool isGourmand = isSlugcat && SlugcatVariant == 2;
								if ( isGourmand || isSuperMario )
								{
									float stompMul = isGourmand ? 100f : 8f;
									stompTarget.Organism?.ApplyDamage( new ZDamageRequest
									{
										Amount = 14f * stompMul,
										Type = ZDamageType.Crush,
										Position = stompTarget.WorldPosition + Vector3.Up * 60f,
										HitGroup = ZHitGroup.Head,
										Attacker = GameObject,
										WeaponId = "goomba_stomp"
									} );
								}
							}
						}
					}

					// Slugcat (sh_slugcat.lua:43 FallDmgFunc): no normal fall damage, only light stun above 1000 HU/s
					if ( isSlugcat )
					{
						if ( fall > 1000f && Organism.Alive && !Organism.GodMode )
							Organism.LightStunPlayer( 2f );
					}
					// Source sv_gravity = 600 HU/s² (default safeSpeed = 500 HU/s ≈ 208 HU / ~3 player heights):
					// - 500..600 HU/s (excess 0..100): light bruise & mild pain (no instant fracture/dislocation/stun)
					// - 600..650 HU/s (excess 100..150): single-leg dislocation band (dmg 11.6..15.8 -> bone 0.71..0.97)
					// - 650..720 HU/s (excess 150..220): single-leg fracture band (dmg 17..28 -> bone >= 1.0)
					// - 720..800 HU/s (excess 220..300): both legs + forced ragdoll + light internal bleed
					// - 800..2940 HU/s (excess 300..2440): severe pelvis compression + shock + heavier internal bleed
					// - >= 2940 HU/s   (excess >= 2440, 3x previous 980 HU/s): schedules delayed fatal death in 10 seconds
					else if ( excess > 0f && totalMul > 0.001f && !Organism.BerserkActive )
					{
						float dmg;
						if ( excess <= 100f )
							dmg = ZMath.Remap( excess, 0f, 100f, 2f, 10f );
						else if ( excess <= 150f )
							dmg = ZMath.Remap( excess, 100f, 150f, 11.6f, 15.8f );
						else if ( excess <= 220f )
							dmg = ZMath.Remap( excess, 150f, 220f, 17f, 28f );
						else if ( excess <= 480f )
							dmg = ZMath.Remap( excess, 220f, 480f, 28f, 95f );
						else
							dmg = 95f + (excess - 480f) * 0.22f;

						dmg *= totalMul;

						if ( excess > 220f )
						{
							// Severe drop impacts both legs simultaneously
							float perLeg = dmg * 0.62f;
							Organism.ApplyDamage( new ZDamageRequest
							{
								Amount = perLeg,
								Type = ZDamageType.Fall,
								Position = WorldPosition,
								HitGroup = ZHitGroup.LeftLeg,
								Penetration = 1f,
								WeaponId = "fall"
							} );
							Organism.ApplyDamage( new ZDamageRequest
							{
								Amount = perLeg,
								Type = ZDamageType.Fall,
								Position = WorldPosition,
								HitGroup = ZHitGroup.RightLeg,
								Penetration = 1f,
								WeaponId = "fall"
							} );
							Organism.LightStunPlayer( 2f );
							if ( !Organism.Superfighter && !Organism.GodMode )
								Organism.InternalBleed += ZMath.Remap( excess, 220f, 480f, 0.5f, 5.5f ) * totalMul;
						}
						else
						{
							Organism.ApplyDamage( new ZDamageRequest
							{
								Amount = dmg,
								Type = ZDamageType.Fall,
								Position = WorldPosition,
								HitGroup = Game.Random.Int( 0, 1 ) == 0 ? ZHitGroup.LeftLeg : ZHitGroup.RightLeg,
								Penetration = 1f,
								WeaponId = "fall"
							} );
						}

						if ( excess > 300f && Organism.Alive )
						{
							// High-altitude vertical compression trauma through pelvis, ribs, and spine
							float torsoDmg = ZMath.Remap( excess, 300f, 480f, 18f, 68f ) * totalMul;
							Organism.ApplyDamage( new ZDamageRequest
							{
								Amount = torsoDmg,
								Type = ZDamageType.Fall,
								Position = WorldPosition + Vector3.Up * 34f,
								HitGroup = ZHitGroup.Pelvis,
								Penetration = 1f,
								WeaponId = "fall"
							} );
							if ( !Organism.Superfighter && !Organism.GodMode )
								Organism.Shock = MathF.Min( Organism.Shock + ZMath.Remap( excess, 300f, 480f, 14f, 42f ) * totalMul, 70f );
						}

						if ( excess > 100f )
							BroadcastFallImpactRpc( WorldPosition );

						// 3x fatal fall speed threshold (default 500 + 2440 = 2940 HU/s) with 10s delayed agonal death
						float fatalExcess = 2440f / Math.Clamp( MathF.Sqrt( totalMul ), 0.5f, 1.5f );
						if ( excess >= fatalExcess && Organism.Alive && !Organism.GodMode && !Organism.Superfighter )
						{
							Organism.ScheduleFatalFallDeath( 10f );
						}
						else if ( excess > 220f && Organism.Alive && !Organism.GodMode )
						{
							Fake?.EnterFake( true );
						}
					}
				}
			}
	}

	private void Server_NotifyJumpPressed()
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		_lastJumpPressTime = Time.Now;
	}

	private void ApplyHostJumpStamina()
	{
		if ( !Organism.IsValid() || !Organism.Alive ) return;
		if ( Time.Now - _lastJumpStaminaAt < 0.18f ) return;
		_lastJumpStaminaAt = Time.Now;
		// Authoritative sv_stamina.lua:135 JumpPower / 10 (never trust client-supplied cost)
		float cost = Math.Clamp( (Controller?.JumpSpeed ?? 200f) / 10f, 0f, 60f );
		if ( !ZConVars.InfStamina && cost > 0f )
			Organism.Stamina = Math.Max( 0f, Organism.Stamina - cost );
		string surfName = Controller?.GroundSurface?.ResourceName?.ToLowerInvariant() ?? "concrete";
		BroadcastJumpTakeoffRpc( surfName, Armor?.Torso is not null );
	}

	private void Server_RequestJumpStamina( float cost )
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		ApplyHostJumpStamina();
	}

	private void Server_RequestArtificerBlastJump()
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		if ( PlayerClass != ZPlayerClassId.Slugcat || SlugcatVariant != 1 || !Controller.IsValid() || !Controller.Body.IsValid() ) return;
		_externalKnockbackUntil = Time.Now + 0.6f;
		var eye = GetEyeTransform();
		Controller.Body.Velocity = Controller.Body.Velocity.WithZ( 500f ) + eye.Forward.WithZ( 0 ).Normal * 280f;
		ZBlastUtil.Detonate( Scene, WorldPosition, 110f, 25f, 40, GameObject, "artificer_blast", ignite: false );
	}

	private void Server_RequestToggleHoldBreath( bool hold )
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() ) return;
		if ( hold && Organism.Stamina >= 90f && Organism.O2 > 12f && Organism.O2Regen > 0f )
			Organism.HoldingBreath = true;
		else
			Organism.HoldingBreath = false;
	}
}

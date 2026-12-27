namespace ZCity;

public sealed partial class ZWeaponController
{
	private static (string Bone, ZHitGroup Group) ResolveHitGroup( SceneTraceResult tr, ZPlayer target, ZHitGroup fallback )
	{
		if ( target.IsValid() )
		{
			var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			var rayDir = tr.Direction.LengthSquared > 0.0001f ? tr.Direction.Normal : Vector3.Zero;
			ZBallistics.ResolvePlayerHitGroup( target, bridge, tr, tr.StartPosition, rayDir, out string resolvedBone, out var resolvedHg, out _ );
			if ( resolvedHg != ZHitGroup.Generic )
				return (string.IsNullOrEmpty( resolvedBone ) ? (resolvedHg == ZHitGroup.Head ? "head" : "spine_2") : resolvedBone, resolvedHg);
		}
		string bone = tr.Hitbox?.Bone?.Name;
		if ( string.IsNullOrEmpty( bone ) && tr.Bone >= 0 ) bone = tr.Bone.ToString();
		ZMath.BoneToHitGroupName( bone ?? "", out var hg );
		if ( hg == ZHitGroup.Generic ) hg = fallback;
		return (string.IsNullOrEmpty( bone ) ? (hg == ZHitGroup.Head ? "head" : "spine_2") : bone, hg);
	}

	/// <summary>
	/// Resolves both standard Rigidbody props and ModelPhysics ragdoll/corpse bone Rigidbodies
	/// together with the real skeleton bone name (fixes broken ragdoll grab, CPR, pulse-check, and limb pinning).
	/// </summary>
	private static bool ResolveRagdollBodyAndBone( SceneTraceResult tr, out Rigidbody rb, out string boneName )
	{
		rb = null;
		boneName = "";
		if ( !tr.GameObject.IsValid() ) return false;

		var mp = tr.GameObject.GetComponent<ModelPhysics>() ?? tr.GameObject.GetComponentInParent<ModelPhysics>();
		if ( mp.IsValid() && mp.Bodies is not null )
		{
			Rigidbody bestRb = null;
			int bestBoneIdx = -1;
			float bestDistSq = float.MaxValue;
			foreach ( var part in mp.Bodies )
			{
				if ( !part.Component.IsValid() ) continue;
				if ( tr.Body is not null && part.Component.PhysicsBody == tr.Body )
				{
					bestRb = part.Component;
					bestBoneIdx = part.Bone;
					break;
				}
				float dSq = part.Component.WorldPosition.DistanceSquared( tr.HitPosition );
				if ( dSq < bestDistSq )
				{
					bestDistSq = dSq;
					bestRb = part.Component;
					bestBoneIdx = part.Bone;
				}
			}
			if ( bestRb.IsValid() )
			{
				rb = bestRb;
				string bn = null;
				if ( bestBoneIdx >= 0 && mp.Model?.Bones?.AllBones is { } allBones )
				{
					foreach ( var b in allBones )
					{
						if ( b.Index == bestBoneIdx ) { bn = b.Name; break; }
					}
				}
				if ( string.IsNullOrEmpty( bn ) ) bn = tr.Hitbox?.Bone?.Name ?? bestRb.GameObject.Name;
				boneName = (bn ?? "").ToLowerInvariant();
				return true;
			}
		}

		rb = tr.GameObject.GetComponent<Rigidbody>() ?? tr.GameObject.GetComponentInParent<Rigidbody>();
		if ( rb.IsValid() )
		{
			boneName = (tr.Hitbox?.Bone?.Name ?? tr.GameObject.Name ?? "").ToLowerInvariant();
			return true;
		}
		return false;
	}

	private static bool IsCheckPulseBone( string bone )
	{
		if ( string.IsNullOrEmpty( bone ) ) return false;
		var b = bone.ToLowerInvariant();
		return b.Contains( "head" ) || b.Contains( "neck" ) || b.Contains( "hand" ) || b.Contains( "forearm" ) || b.Contains( "wrist" );
	}

	private static float GetSlugcatMeleeMul( ZPlayer ply )
	{
		if ( !ply.IsValid() || ply.PlayerClass != ZPlayerClassId.Slugcat ) return 1f;
		return ply.SlugcatVariant == 2 ? 3f : (ply.SlugcatVariant == 4 ? 0.05f : 1f);
	}

	private static float GetDefenderBlockPrimaryDmg( ZPlayer target )
	{
		var tDef = target?.Inventory?.ActiveDef;
		if ( tDef is null ) return 10f;
		if ( tDef.Category == ZWeaponCategory.Hands ) return 10f; // Exact weapon_hands_sh.lua:1194 SWEP.DamagePrimary = 10
		if ( ZWeaponExactData.TryGet( tDef.Id, out var tEx ) && tEx.DamagePrimary > 0.1f ) return tEx.DamagePrimary;
		return MathF.Max( tDef.MeleeDamage1, 4f );
	}
	private void PerformButtstockBash( ZPlayer ply, ZWeaponDef def )
	{
		float weight = _curExact?.Weight > 0.05f ? _curExact.Weight : MathF.Max( def.Weight, 1f );
		float stam = ply.Organism?.Stamina ?? 180f;
		float cd = 1f * (MathF.Max( 0f, weight - 3f ) * 0.2f + 1f) * Math.Clamp( (180f - stam) / 90f, 1f, 2f );
		if ( Time.Now - _buttstockAttackTime < cd ) return;
		if ( ply.GetVelocity().WithZ( 0f ).Length >= 250f ) return;

		_buttstockAttackTime = Time.Now;
		NextFireTime = Time.Now + cd * 0.5f;
		if ( ply.Organism.IsValid() ) ply.Organism.StaminaSubAdd += 3f * weight;

		var eye = ply.GetEyeTransform();
		if ( ply.Controller?.Body.IsValid() == true )
			ply.Controller.Body.Velocity += eye.Forward.WithZ( 0f ).Normal * 40f;
		BroadcastRawSoundRpc( $"weapons/tfa/melee{Game.Random.Int( 1, 6 )}.wav", eye.Position, 0.7f, Game.Random.Float( 0.96f, 1.04f ) );

		var tr = IgnoreSelf( Scene.Trace.Sphere( 6f, eye.Position, eye.Position + eye.Forward * 58f ), ply )
			.UseHitboxes( true ).WithoutTags( "effect", "trigger", "pickup" ).Run();
		if ( !tr.Hit ) return;

		float dmg = 15f * (ply.Organism?.Superfighter == true ? 5f : 1f);
		float wScale = Math.Clamp( 0.75f + weight * 0.2f, 0.85f, 1.55f );
		var target = tr.GameObject?.GetComponentInParent<ZPlayer>() ?? tr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( target.IsValid() && target != ply )
		{
			// Exact homigrad_base/shared.lua:1394,1412: DamageForce = 55, flat velocity push = 75 HU/s (no upward hop or 7500 fake force-stun!)
			if ( target.Controller?.Body.IsValid() == true )
				target.Controller.Body.Velocity += eye.Forward.WithZ( 0f ).Normal * (75f * (ply.Organism?.Superfighter == true ? 5f : 1f));
			target.Weapons?.ApplyCameraPunchToOwner( target, new Angles( Game.Random.Float( -9f, -4f ), Game.Random.Float( -5f, 5f ), 0f ) );
			var (bone, hg) = ResolveHitGroup( tr, target, ZHitGroup.Chest );
			bool isHeadshot = hg is ZHitGroup.Head or ZHitGroup.Neck;
			target.Organism?.ApplyDamage( new ZDamageRequest
			{
				Amount = dmg,
				Type = ZDamageType.Club,
				Position = tr.HitPosition,
				Origin = eye.Position,
				Direction = eye.Forward,
				Force = eye.Forward * 55f,
				BoneName = bone,
				HitGroup = hg,
				Attacker = ply.GameObject,
				WeaponId = def.Id,
				Penetration = 5f,
				BreakBoneMul = 0.33f
			} );
			BroadcastMeleeHitstopRpc( false, isHeadshot ? 0.08f : 0.07f );
			ApplyCameraPunchToOwner( ply, new Angles( 2.6f * wScale, 1.4f * wScale, -2.0f * wScale ) );
			ApplyGunPunchToOwner( ply, new Angles( 3.6f * wScale, 1.8f * wScale, -2.5f * wScale ) );
			ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, Math.Clamp( 1.9f * wScale, 1.4f, 3.2f ), 20f, 0.14f, 140f );
			BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: true, isBlunt: true, isHeavy: isHeadshot || weight >= 3f, isHeadshot: isHeadshot, isBlocked: false, primaryRawSound: $"weapons/tfa/melee_hit_world{Game.Random.Int( 1, 3 )}.wav", volume: 0.95f );
		}
		else if ( corpse.IsValid() )
		{
			corpse.OnDamage( new DamageInfo( dmg, ply.GameObject, null )
			{
				Position = tr.HitPosition,
				Origin = eye.Position,
				Impulse = eye.Forward * 2400f
			} );
			BroadcastMeleeHitstopRpc( false, 0.07f );
			ApplyCameraPunchToOwner( ply, new Angles( 2.2f * wScale, 1.2f * wScale, -1.8f * wScale ) );
			ApplyGunPunchToOwner( ply, new Angles( 3.2f * wScale, 1.5f * wScale, -2.2f * wScale ) );
			ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 1.5f * wScale, 18f, 0.12f, 120f );
			BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: true, isBlunt: true, isHeavy: false, isHeadshot: false, isBlocked: false, primaryRawSound: $"weapons/tfa/melee_hit_world{Game.Random.Int( 1, 3 )}.wav", volume: 0.85f );
		}
		else
		{
			if ( tr.Body is not null && tr.Body.BodyType == PhysicsBodyType.Dynamic )
				tr.Body.ApplyImpulseAt( tr.HitPosition, eye.Forward * 2200f );
			BroadcastMeleeHitstopRpc( true, 0.10f );
			ApplyCameraPunchToOwner( ply, new Angles( 1.4f * wScale, 1.1f * wScale, -1.6f * wScale ) );
			ApplyGunPunchToOwner( ply, new Angles( 1.8f * wScale, 1.4f * wScale, -2.0f * wScale ) );
			ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 1.4f * wScale, 18f, 0.12f, 120f );
			BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: false, isBlunt: true, isHeavy: false, isHeadshot: false, isBlocked: false, primaryRawSound: "physics/metal/weapon_impact_hard3.wav", volume: 0.8f );
		}
	}

	// =========================================================================
	// Exact weapon_hands_sh (drag, air-pin carryent2, continuous CPR, shove, fists)
	// =========================================================================
	private bool TryPerformCprTick( ZPlayer ply )
	{
		if ( !_grabbedBody.IsValid() || !_grabbedRoot.IsValid() || !_grabbedBone.Contains( "spine" ) ) return false;
		var org = ply.Organism;
		if ( org.Superfighter || org.BerserkActive ) return false; // weapon_hands_sh.lua:1028
		if ( Time.Now < _nextCprTime ) return true;

		var gtr = Scene.Trace.Ray( _grabbedBody.WorldPosition, _grabbedBody.WorldPosition + Vector3.Down * 32f )
			.IgnoreGameObjectHierarchy( _grabbedRoot ).WithoutTags( "player", "ragdoll", "effect", "trigger" ).Run();
		if ( !gtr.Hit ) return false;

		_nextCprTime = Time.Now + 0.5f; // 120 BPM
		var bridge = _grabbedRoot.GetComponent<ZRagdollBridge>();
		var corpse = _grabbedRoot.GetComponent<ZCorpse>();
		_grabbedBody.ApplyImpulse( Vector3.Down * 6000f );
		BroadcastRawSoundRpc( $"physics/body/body_medium_impact_soft{Game.Random.Int( 1, 7 )}.wav", _grabbedBody.WorldPosition, 0.65f, Game.Random.Float( 0.95f, 1.05f ) );
		if ( bridge.IsValid() && bridge.OwnerPlayer?.Organism is not null )
			ply.ChatNotice( bridge.OwnerPlayer.Organism.PerformCpr( org.IsDoctor ), ZNotifyTone.Info );
		else if ( corpse.IsValid() )
			ply.ChatNotice( "Performing CPR... no response.", ZNotifyTone.Neutral );
		return true;
	}

	private void TickHandsCarryPhysics( ZPlayer ply, ZWeaponDef def, bool faked )
	{
		if ( !_grabbedBody.IsValid() )
		{
			if ( SyncedHasPinnedCarry ) SetPinnedCarryState( false );
			_furryAssimTarget = null;
			_furryAssimElapsed = 0f;
			return;
		}
		if ( faked || (!_grabPinned && !ply.NetInputAttack2) || (!_grabPinned && def?.Category != ZWeaponCategory.Hands) )
		{
			ReleaseGrab();
			return;
		}

		// Anti-prop-fly: drop carried prop if player is standing on top of it (weapon_hands_sh.lua:926,1807)
		if ( ply.Controller?.IsOnGround == true )
		{
			var dFoot = ply.WorldPosition - _grabbedBody.WorldPosition;
			if ( dFoot.z > 2f && dFoot.z < 36f && dFoot.WithZ( 0f ).LengthSquared < 26f * 26f )
			{
				ReleaseGrab();
				return;
			}
		}

		// Continuous 120 BPM CPR while holding LMB on grounded ragdoll Spine (weapon_hands_sh.lua:1028-1079)
		if ( def?.Category == ZWeaponCategory.Hands && ply.NetInputAttack1 && !_grabPinned )
			TryPerformCprTick( ply );

		// Furry 6s grabbed-ragdoll assimilation (weapon_hands_sh.lua:1085-1093)
		if ( ply.PlayerClass == ZPlayerClassId.Furry && _grabbedRoot.IsValid() )
		{
			var bridge = _grabbedRoot.GetComponent<ZRagdollBridge>();
			var victim = bridge?.OwnerPlayer;
			if ( victim.IsValid() && victim != ply && victim.PlayerClass != ZPlayerClassId.Furry && victim.Organism?.Alive == true )
			{
				if ( _furryAssimTarget != victim ) { _furryAssimTarget = victim; _furryAssimElapsed = 0f; }
				_furryAssimElapsed += Time.Delta;
				if ( _furryAssimElapsed >= 6f && !victim.Organism.FurryInfected )
				{
					victim.Organism.FurryInfected = true;
					BroadcastRawSoundRpc( $"zbattle/furry/lick{Game.Random.Int( 1, 3 )}.wav", _grabbedBody.WorldPosition, 0.7f, 1f );
					ply.ChatNotice( "Assimilated target!", ZNotifyTone.Traitor );
				}
			}
			else { _furryAssimTarget = null; _furryAssimElapsed = 0f; }
		}

		var org = ply.Organism;
		float maxReach = 100f * (org.Superfighter ? 2f : 1f) * (1f + org.Berserk) * (1f + org.Noradrenaline);
		var eye = ply.GetEyeTransform();
		var targetPos = eye.Position + eye.Forward * _grabDist;
		var grabWorld = _grabbedBody.WorldTransform.PointToWorld( _grabLocalOffset );
		var vec = targetPos - grabWorld;
		float len = vec.Length;
		if ( len > maxReach ) { ReleaseGrab(); return; }

		float mul = _grabbedBody.Mass;
		if ( org.Superfighter ) mul *= 5f;
		mul *= 1f + org.Berserk / 5f;
		if ( org.Noradrenaline >= 0.5f ) mul *= 1f + org.Noradrenaline / 5f;

		var vecDir = len > 0.001f ? vec / len : Vector3.Zero;
		var avec = vecDir * (len * 8f) - _grabbedBody.Velocity;
		var force = avec * mul;
		float dotDamp = 1f / MathF.Max( Vector3.Dot( _grabbedBody.Velocity, vecDir ) / 25f, 1f );
		float mag = MathF.Min( force.Length, 3000f ) * dotDamp;
		if ( force.LengthSquared > 0.0001f )
			_grabbedBody.ApplyForceAt( grabWorld, force.Normal * (mag * 50f) );
		// Anti-gravity compensation (Source sv_gravity = 600)
		_grabbedBody.ApplyForce( Vector3.Up * (mul * 580f) );
		_grabbedBody.AngularVelocity *= 0.88f;

		if ( _grabPinned )
		{
			if ( ply.NetInputUse )
				_grabRelRot = Rotation.FromYaw( ply.NetInputMove.y * 120f * Time.Delta ) * Rotation.FromPitch( ply.NetInputMove.x * 120f * Time.Delta ) * _grabRelRot;
			var targetRot = eye.Rotation * _grabRelRot;
			var diff = targetRot * _grabbedBody.WorldRotation.Inverse;
			var angErr = diff.Angles();
			_grabbedBody.AngularVelocity += new Vector3( angErr.roll, angErr.pitch, angErr.yaw ) * (MathF.PI / 180f) * 6f;
		}
	}

	private void HandleHandsPrimary( ZPlayer ply )
	{
		if ( ply.Fake?.IsFaked == true ) return; // LMB while faked is left-arm crawl reach only!

		if ( _grabbedBody.IsValid() )
		{
			if ( TryPerformCprTick( ply ) ) return;

			// Throw carried prop (min(5000, mass*800))
			var eye = ply.GetEyeTransform();
			float power = ply.Organism.Superfighter || ply.Organism.BerserkActive ? 40000f : MathF.Min( 5000f, _grabbedBody.Mass * 800f );
			_grabbedBody.ApplyImpulse( eye.Forward * power );
			ReleaseGrab();
			NextFireTime = Time.Now + 0.35f;
			return;
		}

		var org = ply.Organism;
		if ( org.LArmAmputated && org.RArmAmputated ) return;
		if ( IsBlocking || (ply.NetInputAttack2 && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie) ) return;

		if ( !FistsRaised )
		{
			FistsRaised = true;
			_lastPunchTime = Time.Now;
			NextFireTime = Time.Now + 0.35f;
			return;
		}

		bool coolHands = ply.Inventory?.ActiveWeaponId == "weapon_hg_coolhands";
		bool claws = ply.PlayerClass is ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Furry;
		bool uppercut = !org.RArmAmputated && Time.Now - _lastPunchTime >= 2.0f;
		_lastPunchTime = Time.Now;
		if ( ply.Inventory.HasBrassKnuckles || org.LArmAmputated ) _punchLeftNext = false;
		else if ( org.RArmAmputated ) _punchLeftNext = true;
		else _punchLeftNext = !_punchLeftNext;

		float stamMul = Math.Clamp( (180f - org.Stamina) / 90f, 1f, 2f );
		float baseCd = coolHands ? 0.6f : 0.35f;
		// Exact weapon_hands_sh.lua:51-54,1452-1453 clawClasses extra cooldown (Furry +0.5s, HeadcrabZombie +1.5s)
		float clawExtraCd = ply.PlayerClass == ZPlayerClassId.HeadcrabZombie ? 1.5f
			: (ply.PlayerClass == ZPlayerClassId.Furry ? 0.5f : 0f);
		float extraCd = MathF.Max( uppercut ? 0.5f : 0f, clawExtraCd );
		NextFireTime = Time.Now + baseCd * stamMul + extraCd;
		_meleeBlockLockedUntil = Time.Now + 0.35f + extraCd;
		org.StaminaSubAdd += coolHands ? 6f : 4f; // Route through StaminaSubAdd (sv_stamina.lua:61-84)

		_swingAnim = 1f;
		float animDur = uppercut ? 1.0f : (claws ? 1.0f : 0.5f);
		BroadcastWeaponAnimRpc( uppercut ? "fists_uppercut" : (_punchLeftNext ? "fists_left" : "fists_right"), animDur, false, false, 0.02f );
		ply.BroadcastGestureAnimRpc( claws ? "zombie_attack" : (uppercut ? "range_fists_uppercut" : (_punchLeftNext ? "range_fists_l" : "range_fists_r")) );
		if ( uppercut )
		{
			if ( ply.IsLocalHuman ) _delayedVp1.Add( (Time.Now + 0.06f, new Angles( -15f, 2f, 2f )) );
			else ApplyCameraPunchToOwner( ply, new Angles( -15f, 2f, 2f ) );
		}
		else
		{
			ApplyCameraPunchToOwner( ply, new Angles( -1f, _punchLeftNext ? 2f : -2f, _punchLeftNext ? -8f : 8f ) );
		}

		var e = ply.GetEyeTransform();
		// Authentic fist/claws/coolhands swing sounds (weapon_hands_sh.lua:1456, coolhands/init.lua)
		if ( ply.PlayerClass == ZPlayerClassId.HeadcrabZombie )
			BroadcastRawSoundRpc( $"npc/zombie/claw_miss{Game.Random.Int( 1, 2 )}.wav", e.Position, 0.65f, Game.Random.Float( 0.95f, 1.1f ) );
		else if ( coolHands )
		{
			BroadcastRawSoundRpc( $"player/shove_0{Game.Random.Int( 1, 5 )}.wav", e.Position, 0.65f, Game.Random.Float( 1.1f, 1.2f ) );
			BroadcastRawSoundRpc( $"player/clothes_generic_foley_0{Game.Random.Int( 1, 5 )}.wav", e.Position, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );
		}
		else
			BroadcastRawSoundRpc( "weapons/slam/throw.wav", e.Position, 0.55f, Game.Random.Float( 1.1f, 1.2f ) );

		// Exact weapon_hands_sh.lua:24, 754-755, 1516-1536 reach & hull (40u base / 35u uppercut, ±5u hull / ±8u claws; no air-whiff skate lunge!)
		float fistReach = claws ? 46f : (uppercut ? 38f : 42f);
		var tr = IgnoreSelf( Scene.Trace.Sphere( claws ? 8f : 5f, e.Position, e.Position + e.Forward * fistReach ), ply )
			.UseHitboxes( true ).WithoutTags( "effect", "trigger", "pickup" ).Run();
		// If sphere clipped a nearby corner/wall while an enemy or corpse is directly under crosshair, prefer the direct flesh strike
		if ( !tr.Hit || (tr.GameObject?.GetComponentInParent<ZPlayer>() is null && tr.GameObject?.GetComponentInParent<ZRagdollBridge>() is null && tr.GameObject?.GetComponentInParent<ZCorpse>() is null) )
		{
			var centerTr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * fistReach ), ply )
				.UseHitboxes( true ).WithoutTags( "effect", "trigger", "pickup" ).Run();
			if ( centerTr.Hit && (centerTr.GameObject?.GetComponentInParent<ZPlayer>() is not null || centerTr.GameObject?.GetComponentInParent<ZRagdollBridge>() is not null || centerTr.GameObject?.GetComponentInParent<ZCorpse>() is not null) )
				tr = centerTr;
		}
		if ( !tr.Hit ) return;

		// Exact weapon_hands_sh.lua:1606-1657 & weapon_hg_coolhands/init.lua:834-876 damage & multiplier parity (#558)
		bool isZomb = ply.PlayerClass == ZPlayerClassId.HeadcrabZombie;
		bool isFurry = ply.PlayerClass == ZPlayerClassId.Furry;
		bool hasKnuckles = ply.Inventory.HasBrassKnuckles;
		float zombDmgMul = isZomb ? (uppercut ? 1.6f : 3f) : 1f;
		float coolFurryMul = (coolHands && isFurry) ? (org.BerserkActive ? 10f : 0.85f) : 1f;
		float fistMul = (hasKnuckles ? 1.7f : 1f)
			* GetSlugcatMeleeMul( ply )
			* (org.Superfighter ? 5f : 1f)
			* (org.BerserkActive ? 1f + org.Berserk * 5f : 1f);
		// Bare-hand weapon_hands_sh uppercut calibrated to 1.75x (4.5..6.0 avg 5.25) so 1 bare uppercut NEVER trips ZOrganism DamageSkull (>10)/DamageJaw (>6.25) 1-punch insta-ragdoll;
		// knuckles/claws/superfighter/berserk retain full 3x uppercut, and coolhands CQC uppercut calibrated to 2.2x (15..18.7) instead of 34-dmg 1-tap KO.
		float bareUpperMul = (claws || hasKnuckles || org.Superfighter || org.BerserkActive) ? 3f : 1.75f;
		float rawRoll = (!coolHands && !claws && !hasKnuckles && uppercut)
			? Game.Random.Float( 3.4f, 4.55f )
			: Game.Random.Int( 3, 5 );
		float dmg = coolHands
			? Game.Random.Int( 8, 10 ) * (uppercut ? 2.2f : 1f) * coolFurryMul * fistMul * 0.85f * (isFurry ? 5f : 1f)
			: rawRoll * (uppercut ? bareUpperMul : 1f) * zombDmgMul * fistMul * 0.75f * (claws ? 5f : 1f);

		float fistSideSign = _punchLeftNext ? -1f : 1f;
		var target = tr.GameObject?.GetComponentInParent<ZPlayer>() ?? tr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( target.IsValid() && target != ply )
		{
			// Furry friendly teammate lick-heal (weapon_hands_sh.lua:1460-1476)
			if ( ply.PlayerClass == ZPlayerClassId.Furry && target.PlayerClass == ZPlayerClassId.Furry && target.Organism.IsValid() )
			{
				target.Organism.Pain = MathF.Max( 0f, target.Organism.Pain - 15f );
				BroadcastRawSoundRpc( $"zbattle/furry/lick{Game.Random.Int( 1, 3 )}.wav", tr.HitPosition, 0.7f, Game.Random.Float( 0.95f, 1.05f ) );
				return;
			}

			bool blocked = false;
			if ( target.Weapons?.IsBlocking == true )
			{
				var tEye = target.GetEyeTransform().Position;
				var tFwd = target.SyncedEyeAngles.ToRotation().Forward;
				var (lineDist, _, _) = ZMath.DistanceToLine( tEye + tFwd * 100f, tEye, tr.HitPosition );
				if ( lineDist < 12f && Vector3.Dot( tFwd, (e.Position - tEye).Normal ) > 0.35f )
				{
					blocked = true;
					target.Weapons._lastBlockedHitTime = Time.Now;
					float tStam = target.Organism?.Stamina ?? 180f;
					float tMax = MathF.Max( target.Organism?.StaminaMax ?? 180f, 1f );
					float defDmg = GetDefenderBlockPrimaryDmg( target );
					float selfDmg = 10f * 0.2f; // Exact weapon_hands_sh.lua:1194,1212 (DamagePrimary = 10)
					float bMul = Math.Clamp( (selfDmg / defDmg) / Math.Clamp( tStam / (tMax * 0.66f), 0.1f, 1f ), 0.1f, 1f );
					dmg *= bMul;
					if ( target.Organism.IsValid() )
					{
						float parryFade = 1f - Math.Clamp( (target.Weapons.BlockStartTime - Time.Now + 0.1f), 0f, 0.1f ) / 0.1f;
						target.Organism.StaminaSubAdd += fistMul * Math.Clamp( selfDmg / defDmg, 0.1f, 1f ) * selfDmg * parryFade;
					}
					target.Weapons.ApplyCameraPunchToOwner( target, new Angles( -4f, Game.Random.Float( -4f, 4f ), 0f ) );
					ApplyCameraPunchToOwner( ply, new Angles( -4.5f, fistSideSign * 2.5f, fistSideSign * 4f ) );
					ApplyGunPunchToOwner( ply, new Angles( -5f, fistSideSign * 3f, 4f ) );
				}
			}

			// Exact weapon_hands_sh.lua: never force Chest uppercuts to Head; hit the real aimed hitbox (#558)
			var (bone, hg) = ResolveHitGroup( tr, target, ZHitGroup.Chest );
			bool isHeadshot = hg is ZHitGroup.Head or ZHitGroup.Neck;
			bool heavyPunch = uppercut || claws || (coolHands && isHeadshot) || hasKnuckles || org.Superfighter || org.BerserkActive;
			// Exact weapon_hands_sh.lua:1657 / coolhands:876: Dam:SetDamageForce(AimVec * Mul^2) (1.0f bare human, NEVER 6200-14000 fake force-stun!)
			float luaForce = Math.Clamp( fistMul * fistMul * (blocked ? 0.35f : 1f), 0.25f, 250f );

			target.Organism?.ApplyDamage( new ZDamageRequest
			{
				Amount = dmg,
				Type = claws ? ZDamageType.Slash : ZDamageType.Club,
				Position = tr.HitPosition,
				Origin = e.Position,
				Direction = e.Forward,
				Force = e.Forward * luaForce,
				BoneName = bone,
				HitGroup = hg,
				Attacker = ply.GameObject,
				WeaponId = ply.Inventory?.ActiveWeaponId ?? "weapon_hands_sh",
				Penetration = claws ? 4f : 1f,
				BreakBoneMul = 0.33f
			} );
			if ( target.Organism.IsValid() )
			{
				if ( org.Superfighter ) target.Organism.Immobilization = MathF.Max( target.Organism.Immobilization, 10f );
				else if ( org.BerserkActive ) target.Organism.Immobilization = MathF.Max( target.Organism.Immobilization, 1f );
			}
			// Exact weapon_hands_sh.lua:1557, 1669, 1674, 1677: SelfForce=25 on flesh -> victim push 37.5 HU/s flat (no skyward hop!), attacker nudge 20 HU/s on hit, ViewPunch -5° jab / -24° uppercut
			float fistKb = blocked ? 15f : MathF.Min( 37.5f * (org.Superfighter ? 2f : 1f) * (isZomb ? 4f : 1f) * (org.BerserkActive ? 1f + org.Berserk * 5f : 1f), 220f );
			if ( target.Controller?.Body.IsValid() == true )
				target.Controller.Body.Velocity += e.Forward.WithZ( 0f ).Normal * fistKb;
			if ( ply.Controller?.Body.IsValid() == true )
				ply.Controller.Body.Velocity += e.Forward.WithZ( 0f ).Normal * MathF.Min( 20f * (org.Superfighter ? 2f : 1f) * (isZomb ? 2f : 1f), 60f );
			if ( !blocked )
			{
				target.Weapons?.ApplyCameraPunchToOwner( target, new Angles(
					uppercut ? -24f : -5f,
					-fistSideSign * (uppercut ? 5f : 1.5f),
					fistSideSign * (uppercut ? 5f : 1.5f) ) );
				if ( dmg < 4f )
					target.BroadcastGestureAnimRpc( isHeadshot ? "flinch_head_01" : "flinch_stomach_01" );
			}

			// Exact #529 fist hitstop: 0.14s hardStop on block, 0.06s soft hitstop on flesh
			BroadcastMeleeHitstopRpc( blocked, blocked ? 0.14f : 0.06f );
			if ( !blocked )
			{
				ApplyCameraPunchToOwner( ply, uppercut
					? new Angles( 5.5f, fistSideSign * 3.5f, -fistSideSign * 5f )
					: new Angles( 2.4f, fistSideSign * 2.2f, -fistSideSign * 3.2f ) );
				ApplyGunPunchToOwner( ply, uppercut
					? new Angles( 7f, fistSideSign * 3f, 5f )
					: new Angles( 3.5f, fistSideSign * 2.5f, 2f ) );
				ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, uppercut ? 3.2f : (heavyPunch ? 2.2f : 1.5f), 22f, uppercut ? 0.16f : 0.10f, 115f );
			}

			// Layered visceral melee/fist audio (ZMath.PlayMeleeImpactLayered)
			string primaryFistSfx = blocked ? "Flesh.ImpactSoft"
				: ply.PlayerClass == ZPlayerClassId.HeadcrabZombie ? $"npc/zombie/claw_strike{Game.Random.Int( 1, 3 )}.wav"
				: ply.PlayerClass == ZPlayerClassId.Furry ? $"pwb/weapons/knife/hit{Game.Random.Int( 1, 4 )}.wav"
				: (coolHands && uppercut) ? $"weapons/melee/blunt_heavy{Game.Random.Int( 1, 6 )}.wav"
				: "Flesh.ImpactHard";
			BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: true, isBlunt: !claws, isHeavy: heavyPunch, isHeadshot: isHeadshot, isBlocked: blocked, primaryRawSound: primaryFistSfx, volume: 1.0f );

			if ( org.BerserkActive )
				BroadcastRawSoundRpc( $"zbattle/berserk/unarmed{Game.Random.Int( 1, 9 )}.wav", tr.HitPosition, 0.9f, Game.Random.Float( 0.95f, 1.05f ) );
		}
		else if ( tr.GameObject?.GetComponentInParent<ZCorpse>() is { } hitCorpse )
		{
			bool heavyPunch = uppercut || claws || ply.Inventory.HasBrassKnuckles || org.Superfighter || org.BerserkActive;
			hitCorpse.OnDamage( new DamageInfo( dmg, ply.GameObject, null )
			{
				Position = tr.HitPosition,
				Origin = e.Position,
				Impulse = e.Forward * (uppercut ? 3800f : 1600f)
			} );
			BroadcastMeleeHitstopRpc( false, 0.06f );
			ApplyCameraPunchToOwner( ply, uppercut
				? new Angles( 4.5f, fistSideSign * 3f, -fistSideSign * 4f )
				: new Angles( 2.0f, fistSideSign * 1.8f, -fistSideSign * 2.5f ) );
			ApplyGunPunchToOwner( ply, new Angles( uppercut ? 5.5f : 3f, fistSideSign * 2f, 2f ) );
			ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, uppercut ? 2.4f : 1.3f, 20f, 0.11f, 100f );
			string corpseSfx = ply.PlayerClass == ZPlayerClassId.HeadcrabZombie ? $"npc/zombie/claw_strike{Game.Random.Int( 1, 3 )}.wav"
				: ply.PlayerClass == ZPlayerClassId.Furry ? $"pwb/weapons/knife/hit{Game.Random.Int( 1, 4 )}.wav"
				: "Flesh.ImpactHard";
			BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: true, isBlunt: !claws, isHeavy: heavyPunch, isHeadshot: false, isBlocked: false, primaryRawSound: corpseSfx, volume: 0.95f );
		}
		else if ( tr.GameObject?.GetComponentInParent<ZDoor>() is { } door && claws )
		{
			door.Kick( ply, dmg, e.Forward );
			BroadcastMeleeHitstopRpc( true, 0.14f );
			ApplyCameraPunchToOwner( ply, new Angles( 2.0f, fistSideSign * 1.8f, -fistSideSign * 2.5f ) );
			ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 2.4f, 18f, 0.14f, 120f );
			BroadcastRawSoundRpc( $"doors/vent_open{Game.Random.Int( 1, 3 )}.wav", tr.HitPosition, 0.75f, 1f );
			BroadcastRawSoundRpc( $"physics/wood/wood_crate_impact_hard{Game.Random.Int( 1, 4 )}.wav", tr.HitPosition, 0.85f, 1f );
		}
		else
		{
			if ( tr.Body is not null && tr.Body.BodyType == PhysicsBodyType.Dynamic )
				tr.Body.ApplyImpulseAt( tr.HitPosition, e.Forward * (uppercut ? 5000f : 2800f) );

			// CoolHands barehand hard-wall self-pain & glass-break self-cut
			string surf = tr.Surface?.ResourceName?.ToLowerInvariant() ?? "";
			if ( !claws && !ply.Inventory.HasBrassKnuckles && surf.Contains( "glass" ) )
				org.AddWound( 3f, _punchLeftNext ? "hand_L" : "hand_R", tr.HitPosition, false, null, -e.Forward );
			if ( coolHands && !ply.Inventory.HasBrassKnuckles && (surf.Contains( "concrete" ) || surf.Contains( "metal" ) || surf.Contains( "brick" ) || surf.Contains( "rock" )) )
			{
				org.PainAdd += Game.Random.Float( 3f, 6f ) * (uppercut ? 2.5f : 1.5f);
				org.AddWound( 1.5f, _punchLeftNext ? "hand_L" : "hand_R", tr.HitPosition, false, null, -e.Forward );
			}

			BroadcastMeleeHitstopRpc( true, 0.14f );
			ApplyCameraPunchToOwner( ply, new Angles( uppercut ? 2.2f : 1.2f, fistSideSign * 1.2f, -fistSideSign * 1.8f ) );
			ApplyGunPunchToOwner( ply, new Angles( uppercut ? 2.8f : 1.6f, fistSideSign * 1.5f, 1.5f ) );
			ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, uppercut ? 1.8f : 1.0f, 20f, 0.09f, 95f );

			string worldFistSfx = ply.PlayerClass == ZPlayerClassId.Furry ? "pwb/weapons/knife/hitwall.wav"
				: coolHands ? $"weapons/melee/blunt_light{Game.Random.Int( 1, 8 )}.wav"
				: "Flesh.ImpactSoft";
			BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: false, isBlunt: !claws, isHeavy: uppercut, isHeadshot: false, isBlocked: false, primaryRawSound: worldFistSfx, volume: 0.85f );

			if ( org.BerserkActive )
				BroadcastRawSoundRpc( $"physics/concrete/boulder_impact_hard{Game.Random.Int( 1, 4 )}.wav", tr.HitPosition, 0.85f, Game.Random.Float( 0.95f, 1.05f ) );
		}
	}

	private void HandleHandsSecondary( ZPlayer ply )
	{
		if ( ply.Fake?.IsFaked == true ) return; // RMB while faked is right-arm crawl reach only!

		if ( FistsRaised && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie )
		{
			if ( ply.Organism.LArmAmputated && ply.Organism.RArmAmputated ) return;
			if ( Time.Now < _meleeBlockLockedUntil || Time.Now - BlockStartTime < 0.6f ) return;
			IsBlocking = true;
			BlockStartTime = Time.Now;
			NextFireTime = Time.Now + 0.5f;
			BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", ply.GetEyeTransform().Position, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );
			ApplyGunPunchToOwner( ply, new Angles( -2f, 0f, 3f ) );
			return;
		}
		if ( ply.Organism.Handcuffed ) return;
		var e = ply.GetEyeTransform();
		bool claws = ply.PlayerClass is ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Furry;
		bool coolHands = ply.Inventory?.ActiveWeaponId == "weapon_hg_coolhands";
		var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 45f ), ply )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		if ( !tr.Hit )
			tr = IgnoreSelf( Scene.Trace.Sphere( claws ? 8f : 5f, e.Position, e.Position + e.Forward * 45f ), ply )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
		if ( !tr.Hit ) return;

		var other = tr.GameObject?.GetComponentInParent<ZPlayer>();
		if ( other.IsValid() && other != ply && !(other.Fake?.IsFaked ?? false) )
		{
			if ( coolHands )
				BroadcastRawSoundRpc( $"weapons/melee/blunt_light{Game.Random.Int( 1, 8 )}.wav", tr.HitPosition, 0.7f, Game.Random.Float( 0.9f, 1.1f ) );
			else
				BroadcastRawSoundRpc( "Flesh.ImpactSoft", tr.HitPosition, 0.65f, Game.Random.Float( 0.95f, 1.05f ) );

			bool stunShove = ply.Organism.Superfighter || ply.Organism.BerserkActive || claws
				|| ply.PlayerData?.TraitorSubRole == ZTraitorSubRole.Infiltrator;
			if ( stunShove )
			{
				other.Organism?.LightStunPlayer( 3f );
				// Auto-grab spawned ragdoll on heavy shove (weapon_hands_sh.lua:813-829)
				var ragBody = other.Fake?.GetBoneBody( "spine_2" ) ?? other.Fake?.GetBoneBody( "pelvis" );
				if ( ragBody.IsValid() && other.Fake?.RagdollObject.IsValid() == true )
				{
					_grabbedBody = ragBody;
					_grabbedRoot = other.Fake.RagdollObject;
					_grabbedBone = "spine_2";
					_grabLocalOffset = Vector3.Zero;
					_grabRelRot = e.Rotation.Inverse * ragBody.WorldRotation;
					_grabDist = 28f;
					SetPinnedCarryState( false );
				}
			}
			else if ( other.Controller?.Body.IsValid() == true )
			{
				if ( ply.Controller?.Body.IsValid() == true ) ply.Controller.Body.Velocity += e.Forward * 20f;
				other.Controller.Body.Velocity += e.Forward * (ply.NetInputRun ? 50f : -50f);
			}
			NextFireTime = Time.Now + 0.25f;
			return;
		}

		// Immediately re-wake settled/frozen corpses when grabbed so dragging works seamlessly!
		var grabCorpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( grabCorpse.IsValid() && grabCorpse.IsPhysicsFrozen )
			grabCorpse.WakePhysics();

		if ( tr.Body is not null && (tr.Body.BodyType == PhysicsBodyType.Dynamic || grabCorpse.IsValid()) && ResolveRagdollBodyAndBone( tr, out var rb, out var boneName ) )
		{
			_grabbedBody = rb;
			_grabbedRoot = tr.GameObject.Root;
			_grabbedBone = boneName;
			_grabLocalOffset = rb.WorldTransform.PointToLocal( tr.HitPosition );
			_grabRelRot = e.Rotation.Inverse * rb.WorldRotation;
			_grabDist = Math.Clamp( tr.Distance, 14f, 40f );
			SetPinnedCarryState( false );
			BroadcastRawSoundRpc( "Flesh.ImpactSoft", tr.HitPosition, 0.45f, Game.Random.Float( 0.95f, 1.05f ) );

			// Transfer VX contact poison when grabbing poisoned props (weapon_hands_sh.lua:865-870)
			var poisoned = tr.GameObject.GetComponentInParent<ZPoisonedProp>();
			if ( poisoned.IsValid() && poisoned.IsVxPoisoned && ply.Organism.IsValid() && ply.Organism.Poison2Start <= 0f )
			{
				ply.Organism.Poison2Start = Time.Now;
				poisoned.IsVxPoisoned = false;
				ply.Notify( "My hand tingles strangely...", ZNotifyTone.Warn, 3f );
			}
		}
	}

	// =========================================================================
	// Exact weapon_melee 7-ray fan sweep + hitstop + perfect parry + CutDuct + throwables
	// =========================================================================
	private void StartMeleeThrow( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( _pendingMeleeThrowItem is not null ) return;
		if ( IsBlocking ) { IsBlocking = false; _lastBlockEndTime = Time.Now; }
		_pendingMeleeThrowItem = item;
		_pendingMeleeThrowId = def.Id;
		_pendingMeleeThrowSpawned = false;
		const float releaseDelay = 0.13f;
		const float totalDur = 0.40f;
		_pendingMeleeThrowReleaseAt = Time.Now + releaseDelay;
		_pendingMeleeThrowDoneAt = Time.Now + totalDur;
		NextFireTime = Time.Now + 0.55f;
		MeleeThrowHideWeapon = false;

		bool isSpear = ZThrownMeleeProp.IsSpearWeapon( def.Id );
		BroadcastWeaponAnimRpc( "attack", isSpear ? 0.55f : 0.48f, false, false, 0.03f );
		BroadcastMeleeThrowAnimRpc( def.Id, releaseDelay, totalDur );
		ply.BroadcastGestureAnimRpc( isSpear ? "range_spear_throw" : "range_grenade" );
	}

	private void TickPendingMeleeThrow( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( _pendingMeleeThrowItem is null ) return;
		if ( def is null || item is null || item != _pendingMeleeThrowItem || !ply.Inventory.Items.Contains( _pendingMeleeThrowItem ) )
		{
			FlushPendingMeleeThrow( ply, selectHands: false );
			return;
		}
		if ( !_pendingMeleeThrowSpawned && Time.Now >= _pendingMeleeThrowReleaseAt )
		{
			_pendingMeleeThrowSpawned = true;
			MeleeThrowHideWeapon = true;
			SpawnThrownMeleeFromPlayer( ply, def, item );
		}
		if ( _pendingMeleeThrowSpawned && Time.Now >= _pendingMeleeThrowDoneAt )
		{
			FlushPendingMeleeThrow( ply, selectHands: true );
		}
	}

	private void FlushPendingMeleeThrow( ZPlayer ply, bool selectHands = false )
	{
		if ( !Networking.IsHost || _pendingMeleeThrowItem is null ) return;
		var item = _pendingMeleeThrowItem;
		bool spawned = _pendingMeleeThrowSpawned;
		_pendingMeleeThrowItem = null;
		_pendingMeleeThrowId = "";
		_pendingMeleeThrowSpawned = false;
		_pendingMeleeThrowReleaseAt = 0f;
		_pendingMeleeThrowDoneAt = 0f;
		MeleeThrowHideWeapon = false;
		if ( spawned && ply.IsValid() && ply.Inventory.IsValid() )
		{
			if ( ply.Inventory.Items.Contains( item ) )
				ply.Inventory.RemoveItem( item );
			if ( selectHands )
				ply.Inventory.SelectHands();
		}
	}

	private void SpawnThrownMeleeFromPlayer( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		var e = ply.GetEyeTransform();
		ZWeaponExactData.TryGet( def.Id, out var tEx );
		float primDmg = tEx?.DamagePrimary > 0.1f ? tEx.DamagePrimary : MathF.Max( def.MeleeDamage1, 15f );
		// Exact per-weapon Lua CustomAttack2 throw damage / penetration / MaxSpeed parity
		(float throwSpeed, float throwDmg, float throwPen) = def.Id switch
		{
			"weapon_hg_spear" or "weapon_hg_spear_knife" => (1500f, 45f, 10f),
			"weapon_hg_spear_pro" => (1500f, 50f, 10f),
			"weapon_tomahawk" or "weapon_hatchet" => (1500f, 25f, 5f),
			"weapon_brick" => (700f, 9f, 1f),
			"weapon_hg_bottle" => (1300f, 15f, 1f),
			"weapon_hg_mug" => (1100f, primDmg * 0.7f, 1f),
			"weapon_hg_glassshard" or "weapon_hg_glassshard_taped" => (1200f, primDmg * 0.7f, 1f),
			"weapon_hg_shuriken" => (1500f, 15f, 1f),
			_ => (1100f, primDmg, !IsMeleeAttackBlunt( def, true, 0 ) ? 5f : 1f)
		};
		bool isSharp = !IsMeleeAttackBlunt( def, true, 0 ) || def.Id == "weapon_hg_shuriken";
		bool shatters = def.Id is "weapon_hg_bottle" or "weapon_hg_mug" or "weapon_hg_glassshard" or "weapon_hg_glassshard_taped";
		bool isSpear = ZThrownMeleeProp.IsSpearWeapon( def.Id );

		float fwdOff = isSpear ? 32f : 20f;
		float traceFwd = isSpear ? 44f : fwdOff;
		var wallEnd = e.Position + e.Forward * traceFwd + e.Right * 4f;
		var wallTr = IgnoreSelf( Scene.Trace.Ray( e.Position, wallEnd ), ply )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		var spawnPos = wallTr.Hit
			? (wallTr.HitPosition - e.Forward * (isSpear ? 14f : 4f))
			: (e.Position + e.Forward * fwdOff + e.Right * 4f);

		ZThrownMeleeProp.Spawn( Scene, item, def, spawnPos, e.Rotation, e.Forward * throwSpeed + ply.GetVelocity() * 0.5f, ply, isSharp, shatters, throwDmg, throwPen, throwSpeed );
		BroadcastRawSoundRpc( "weapons/slam/throw.wav", e.Position, 0.72f, Game.Random.Float( 1.05f, 1.2f ) );
		ApplyCameraPunchToOwner( ply, new Angles( 2.5f, 0f, 0f ) );
	}

	/// <summary>Progressive RMB duct-cut (sharp melee & hammer claw), claw nail-pull (hammer Mode 1), & E+LMB crowbar door pry.</summary>
	private bool TryTickMeleeSecondaryHold( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( def is null || item is null ) { _doorCutTarget = null; _ragdollCutTarget = null; _doorCutProgress = 0f; return false; }
		bool faked = ply.Fake?.IsFaked ?? false;
		if ( faked ) return false;

		var e = ply.GetEyeTransform();
		// Crowbar E+LMB locked-door prying (weapon_hg_crowbar)
		if ( def.Id is "weapon_hg_crowbar" or "weapon_hg_crowbar_gordon" && ply.NetInputUse && ply.NetInputAttack1 )
		{
			var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 72f ), ply )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			var door = tr.GameObject?.GetComponentInParent<ZDoor>();
			if ( door.IsValid() && (door.IsLocked || door.IsJammed) && !door.IsBroken )
			{
				_ragdollCutTarget = null;
				if ( _doorCutTarget != door ) { _doorCutTarget = door; _doorCutProgress = 0f; }
				_doorCutProgress += Time.Delta;
				if ( Time.Now >= _doorCutNextSfx )
				{
					_doorCutNextSfx = Time.Now + 0.85f;
					BroadcastRawSoundRpc( "physics/metal/metal_canister_impact_hard1.wav", tr.HitPosition, 0.65f, Game.Random.Float( 0.85f, 1.05f ) );
				}
				if ( _doorCutProgress >= 6f )
				{
					door.SetLocked( false, jammed: false );
					BroadcastRawSoundRpc( "doors/latchunlocked1.wav", tr.HitPosition, 0.85f, 1f );
					ply.ChatNotice( "Pried the door open!", ZNotifyTone.Good );
					_doorCutTarget = null;
					_doorCutProgress = 0f;
				}
				return true;
			}
		}

		if ( !ply.NetInputAttack2 || _meleeInAttack )
		{
			_doorCutTarget = null;
			_ragdollCutTarget = null;
			_doorCutProgress = 0f;
			return false;
		}

		bool isHammerClaw = def.Id == "weapon_hammer" && item.ModeFlag == 1;
		// Sharp melee OR Hammer Mode 1 (Claw) RMB CutDuct BEFORE nail-pull / CanBlock (weapon_melee.lua:1486, weapon_hammer.lua:277-278; #439 #8, #453 #7)
		bool canCutDuct = isHammerClaw || (def.Category == ZWeaponCategory.Melee && !IsMeleeAttackBlunt( def, true, 0 ));
		if ( canCutDuct )
		{
			var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 72f ), ply )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			var door = tr.GameObject?.GetComponentInParent<ZDoor>();
			// Guard strictly on HasDuctTape so normal downed bodies NEVER hijack blocking or knife throws (#439 #8)
			if ( bridge.IsValid() && bridge.OwnerPlayer?.Fake is { IsValid: true, HasDuctTape: true } tapeFake )
			{
				_doorCutTarget = null;
				var rRoot = bridge.GameObject.Root;
				if ( _ragdollCutTarget != rRoot ) { _ragdollCutTarget = rRoot; _doorCutProgress = 0f; }
				_doorCutProgress += Time.Delta;
				if ( Time.Now >= _doorCutNextSfx )
				{
					_doorCutNextSfx = Time.Now + 0.55f;
					BroadcastRawSoundRpc( "tapetear.mp3", tr.HitPosition, 0.7f, Game.Random.Float( 0.95f, 1.05f ) );
				}
				if ( _doorCutProgress >= 0.85f )
				{
					_doorCutProgress = 0f;
					if ( tapeFake.TryCutRestraint( 1f ) )
						ply.ChatNotice( "Cut duct tape restraint!", ZNotifyTone.Good );
				}
				return true;
			}
			// Only cut taped doors (door.TapeHealth > 0f — NOT nailed or wedged doors!)
			if ( door.IsValid() && door.TapeHealth > 0f )
			{
				_ragdollCutTarget = null;
				if ( _doorCutTarget != door ) { _doorCutTarget = door; _doorCutProgress = 0f; }
				_doorCutProgress += Time.Delta * 10f;
				if ( Time.Now >= _doorCutNextSfx )
				{
					_doorCutNextSfx = Time.Now + 0.55f;
					door.CutTape( 18f, ply );
				}
				return true;
			}
		}

		// Hammer Mode 1 (Claw) RMB nail-pulling (2.0s hold -> unjam + refund nail; guard strictly on HasNails; #439 #8)
		if ( isHammerClaw )
		{
			var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 72f ), ply )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			var door = tr.GameObject?.GetComponentInParent<ZDoor>();
			var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			if ( door.IsValid() && door.IsJammed && door.NailCount > 0 )
			{
				_ragdollCutTarget = null;
				if ( _doorCutTarget != door ) { _doorCutTarget = door; _doorCutProgress = 0f; }
				_doorCutProgress += Time.Delta;
				if ( Time.Now >= _doorCutNextSfx )
				{
					_doorCutNextSfx = Time.Now + 0.7f;
					BroadcastRawSoundRpc( "nail_pull.mp3", tr.HitPosition, 0.75f, Game.Random.Float( 0.95f, 1.05f ) );
				}
				if ( _doorCutProgress >= 2.0f )
				{
					if ( door.RemoveNail( ply ) )
					{
						item.MedPool += 1f;
						ply.Inventory.PushSync();
					}
					_doorCutTarget = null;
					_doorCutProgress = 0f;
				}
				return true;
			}
			if ( bridge.IsValid() && bridge.OwnerPlayer?.Fake is { IsValid: true, HasNails: true } nailFake )
			{
				_doorCutTarget = null;
				var rRoot = bridge.GameObject.Root;
				if ( _ragdollCutTarget != rRoot ) { _ragdollCutTarget = rRoot; _doorCutProgress = 0f; }
				_doorCutProgress += Time.Delta;
				if ( Time.Now >= _doorCutNextSfx )
				{
					_doorCutNextSfx = Time.Now + 0.7f;
					BroadcastRawSoundRpc( "nail_pull.mp3", tr.HitPosition, 0.75f, Game.Random.Float( 0.95f, 1.05f ) );
				}
				if ( _doorCutProgress >= 2.0f )
				{
					if ( nailFake.TryPullNail( tr.HitPosition ) )
					{
						item.MedPool += 1f;
						ply.Inventory.PushSync();
						ply.ChatNotice( "Pulled a nail free (+1 nail).", ZNotifyTone.Good );
					}
					_doorCutProgress = 0f;
				}
				return true;
			}
		}

		_doorCutTarget = null;
		_ragdollCutTarget = null;
		_doorCutProgress = 0f;
		return false;
	}

	private void PerformMelee( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, bool primary )
	{
		var ex = _curExact;
		// Exact weapon_melee.lua:1074 — melee suicide cut-throat / blunt trauma execution
		if ( IsSuiciding && def.CanSuicide )
		{
			if ( ply.PlayerClass == ZPlayerClassId.Furry )
			{
				ply.Notify( "I... I can't do it...", ZNotifyTone.Neutral, 3f );
				NextFireTime = Time.Now + 0.5f;
				return;
			}
			var eye = ply.GetEyeTransform();
			bool bluntSui = IsMeleeAttackBlunt( def, true, item.ModeFlag );
			string suiSfx = bluntSui
				? "player/flesh/flesh_bullet_impact_03.wav"
				: (!string.IsNullOrEmpty( ex?.Attack2HitFlesh ) ? ex.Attack2HitFlesh : "snd_jack_hmcd_knifestab.wav");
			BroadcastRawSoundRpc( suiSfx, eye.Position, 0.9f, 1f );
			ply.Organism.LastDeathCause = $"Self-inflicted wound ({def.Name})";
			ply.Organism.ApplyDamage( new ZDamageRequest
			{
				Amount = bluntSui ? 140f : 110f,
				Type = bluntSui ? ZDamageType.Club : ZDamageType.Slash,
				Position = eye.Position - Vector3.Up * 5f,
				Origin = eye.Position + eye.Forward * 6f,
				Direction = -eye.Forward,
				BoneName = "neck_0",
				HitGroup = bluntSui ? ZHitGroup.Head : ZHitGroup.Neck,
				Attacker = ply.GameObject,
				WeaponId = def.Id,
				Penetration = 15f,
				BleedMul = bluntSui ? 1.5f : 4f,
				BreakBoneMul = bluntSui ? 3f : 0.5f
			} );
			IsSuiciding = false;
			NextFireTime = Time.Now + 1.0f;
			return;
		}

		// Throwable melee weapons: RMB (blocking/aiming) + LMB throws the weapon with 2-phase animation!
		if ( primary && (IsBlocking || ply.NetInputAttack2) && IsMeleeThrowable( def.Id ) )
		{
			StartMeleeThrow( ply, def, item );
			return;
		}

		// Exact weapon_melee.lua:1450,1553 — pressing LMB while blocking drops block and performs SecondaryAttack (locked 1s after blocked hit)
		// Also allow weapon_hammer Mode 0 RMB+LMB nailing even if Stamina <= 90 prevented IsBlocking (#439 #3)
		bool blockRiposte = false;
		if ( IsBlocking )
		{
			if ( Time.Now < _lastBlockedHitTime + 1f ) return;
			IsBlocking = false;
			_lastBlockEndTime = Time.Now;
			BroadcastRawSoundRpc( "pwb2/weapons/mac11/draw.wav", ply.GetEyeTransform().Position, 0.35f, 1f );
			blockRiposte = true;
		}
		else if ( def.Id == "weapon_hammer" && item.ModeFlag == 0 && ply.NetInputAttack2 )
		{
			blockRiposte = true;
		}

		bool wantSecondary = blockRiposte || !primary || (CanMeleeToggleMode( def.Id ) && item.ModeFlag != 0);
		if ( wantSecondary && !CanMeleeSecondary( def.Id ) ) wantSecondary = false;
		bool usePrimary = !wantSecondary;
		bool twoHanded = ex?.TwoHanded ?? def.TwoHanded;
		if ( twoHanded && ply.Organism.LArmAmputated ) return;

		float mul = 1f / Math.Clamp( (180f - ply.Organism.Stamina) / 90f, 1f, 2f );
		float windup = usePrimary ? (ex?.AttackTime > 0.01f ? ex.AttackTime : 0.2f) : (ex?.Attack2Time > 0.01f ? ex.Attack2Time : 0.1f);
		float activeLen = usePrimary ? (ex?.AttackTimeLength > 0.01f ? ex.AttackTimeLength : 0.15f) : (ex?.Attack2TimeLength > 0.01f ? ex.Attack2TimeLength : 0.1f);
		float wait = usePrimary ? (ex?.WaitTime1 > 0.05f ? ex.WaitTime1 : def.MeleeDelay) : (ex?.WaitTime2 > 0.05f ? ex.WaitTime2 : def.MeleeDelay * 0.8f);
		float animDur = usePrimary ? (ex?.AnimTime1 > 0.05f ? ex.AnimTime1 : 0.65f) : (ex?.AnimTime2 > 0.05f ? ex.AnimTime2 : 0.55f);

		_meleeInAttack = true;
		_meleeHitConsumed = false;
		_meleeWeaponId = def.Id;
		_meleeIsPrimary = usePrimary;
		_meleeWindupEnd = Time.Now + windup / mul;
		_meleeRawActiveLen = activeLen;
		_meleeActiveLen = activeLen / mul;
		_meleeActiveEnd = _meleeWindupEnd + _meleeActiveLen;
		_meleeNextMultiTick = 0f;
		_meleePrevSweepFrac = 1f;
		_meleeSwingSfxPlayed = false;
		_meleeHitEnts.Clear();
		_meleeFxHitEnts.Clear();
		NextFireTime = Time.Now + (wait + windup) / mul;
		_swingAnim = 1f;
		BroadcastWeaponAnimRpc( usePrimary ? "attack" : "attack2", animDur / mul, false, false, 0.03f );
		string meleeGesture = def.Id is "weapon_hg_sledgehammer" or "weapon_hg_axe" or "weapon_hg_shovel" or "weapon_ram"
			? "range_slam"
			: (string.Equals( ex?.HoldType ?? ComputeHoldType( ply ), "knife", StringComparison.OrdinalIgnoreCase ) ? "range_knife"
			: (twoHanded ? "range_melee2" : "range_melee"));
		ply.BroadcastGestureAnimRpc( meleeGesture );
	}

	private void TickMeleeSwing( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		if ( !_meleeInAttack ) return;
		if ( def is null || def.Id != _meleeWeaponId || Time.Now >= _meleeActiveEnd )
		{
			_meleeInAttack = false;
			_meleeHitConsumed = false;
			return;
		}
		if ( Time.Now < _meleeWindupEnd ) return;
		if ( _meleeHitConsumed ) return;

		var ex = _curExact;
		var e = ply.GetEyeTransform();
		float velLen = ply.GetVelocity().Length;
		bool isBlunt = IsMeleeAttackBlunt( def, _meleeIsPrimary, item?.ModeFlag ?? 0 );
		if ( !_meleeSwingSfxPlayed )
		{
			_meleeSwingSfxPlayed = true;
			float stamCost = (_meleeIsPrimary ? (ex?.StaminaPrimary ?? (def.TwoHanded ? 18f : 10f)) : (ex?.StaminaSecondary ?? 8.5f)) * 0.5f * Math.Clamp( velLen / 200f, 1f, 1.25f );
			ply.Organism.StaminaSubAdd += stamCost;
			string swingSfx = def.Id == "weapon_hg_stunstick" ? "weapons/mmod/stunstick/stunstick_swing1.wav" : "weapons/slam/throw.wav";
			BroadcastRawSoundRpc( swingSfx, e.Position, 0.72f, Game.Random.Float( 0.95f, 1.05f ) );
			var vp = _meleeIsPrimary ? (ex?.ViewPunch1 ?? new Angles( 2f, 0f, 0f )) : (ex?.ViewPunch2 ?? new Angles( 0f, 1f, 0f ));
			ApplyCameraPunchToOwner( ply, vp );
		}

		// Deterministic 66Hz tick pacing for MultiDmg slashes so DPS matches GMod 66Hz Lua at 30/60/144/240 FPS!
		bool multi = _meleeIsPrimary ? (ex?.MultiDmg1 ?? false) : (ex?.MultiDmg2 ?? false);
		if ( multi )
		{
			if ( Time.Now < _meleeNextMultiTick ) return;
			_meleeNextMultiTick = Time.Now + (1f / 66f);
		}

		float inAttackL = Math.Clamp( (_meleeActiveEnd - Time.Now) / MathF.Max( _meleeActiveLen, 0.01f ), 0f, 1f );
		float prevL = Math.Clamp( _meleePrevSweepFrac, inAttackL, 1f );
		_meleePrevSweepFrac = inAttackL;
		float swingAng = _meleeIsPrimary ? (ex?.SwingAng ?? -90f) : (ex?.SwingAng2 ?? 0f);
		// Respect AttackRads == 0f / AttackRads2 == 0f for straight shoves & ram thrusts! (#108 item 5)
		float attackRads = _meleeIsPrimary ? (ex is not null ? ex.AttackRads : 45f) : (ex is not null ? ex.AttackRads2 : 65f);
		float baseLen = _meleeIsPrimary ? (ex?.AttackLen1 > 5f ? ex.AttackLen1 : def.MeleeReach) : (ex?.AttackLen2 > 5f ? ex.AttackLen2 : def.MeleeReach * 0.85f);
		float len = baseLen + MathF.Min( velLen * 0.05f, 40f );
		// Keep primary reach floor >= 0.85 so short knives never shrink inside the player's own capsule! (#385)
		float reach = (_meleeIsPrimary ? MathF.Max( 0.85f, 1f - MathF.Abs( (0.5f - inAttackL) * 2f ) ) : 1f) * len;
		float weight = ex?.Weight > 0.05f ? ex.Weight : def.Weight;
		float sphereRad = attackRads < 10f ? 3.8f : (isBlunt ? 4.8f : 4.2f);
		float swingSign = swingAng >= 0f ? 1f : -1f;

		// Continuous interpolated sphere-arc sweep (zero 7-deg blind gaps between fixed ticks) + guaranteed center-crosshair apex check.
		// Prioritize valid flesh / corpse / door targets over incidental wall grazes in the same tick!
		int bestPriority = -1; // 3 = living player/ragdoll, 2 = corpse, 1 = door, 0 = world/prop
		float bestDist = float.MaxValue;
		SceneTraceResult bestTr = default;
		Vector3 bestDir = e.Forward;

		void ConsiderTrace( Vector3 dir, float rad, float dist )
		{
			var tr = IgnoreSelf( rad > 0.1f ? Scene.Trace.Sphere( rad, e.Position, e.Position + dir * dist ) : Scene.Trace.Ray( e.Position, e.Position + dir * dist ), ply )
				.UseHitboxes( true ).WithoutTags( "effect", "trigger", "pickup" ).Run();
			if ( !tr.Hit || !tr.GameObject.IsValid() ) return;
			var root = tr.GameObject.Root;
			if ( !multi && _meleeHitEnts.Contains( root ) ) return;

			var br = tr.GameObject.GetComponentInParent<ZRagdollBridge>();
			var tgt = tr.GameObject.GetComponentInParent<ZPlayer>() ?? br?.OwnerPlayer;
			int prio = (tgt.IsValid() && tgt != ply) ? 3
				: tr.GameObject.GetComponentInParent<ZCorpse>() is not null ? 2
				: tr.GameObject.GetComponentInParent<ZDoor>() is not null ? 1
				: 0;
			if ( prio > bestPriority || (prio == bestPriority && tr.Distance < bestDist) )
			{
				bestPriority = prio;
				bestDist = tr.Distance;
				bestTr = tr;
				bestDir = dir;
			}
		}

		// Guaranteed center-crosshair check at visual sweep apex (wide arcs cross center at inAttackL ~0.50; straight thrusts stay immediate)
		bool centerApexWindow = (attackRads >= 10f && _meleeRawActiveLen > 0.04f)
			? (inAttackL >= 0.15f && inAttackL <= 0.62f)
			: (inAttackL >= 0.12f && inAttackL <= 0.92f);
		if ( centerApexWindow )
		{
			ConsiderTrace( e.Forward, sphereRad, reach );
			ConsiderTrace( e.Forward, 0f, reach + 3f );
		}

		// Interpolate across prevL -> inAttackL in 6 smooth sphere steps (eliminates tick-to-tick blind gaps)
		const int sweepSteps = 6;
		for ( int i = 0; i <= sweepSteps; i++ )
		{
			float tFrac = sweepSteps > 0 ? (float)i / sweepSteps : 0f;
			float sampleL = MathX.Lerp( prevL, inAttackL, tFrac );
			float yawOff = (0.5f - sampleL) * attackRads;
			var rayRot = e.Rotation * Rotation.FromAxis( Vector3.Forward, swingAng ) * Rotation.FromAxis( Vector3.Up, yawOff );
			ConsiderTrace( rayRot.Forward, sphereRad, reach );
		}

		if ( bestPriority < 0 ) return;

		{
			var tr = bestTr;
			var dir = bestDir;
			var root = tr.GameObject.Root;
			_meleeHitEnts.Add( root );

			var bridge = tr.GameObject.GetComponentInParent<ZRagdollBridge>();
			var door = tr.GameObject.GetComponentInParent<ZDoor>();
			var corpse = tr.GameObject.GetComponentInParent<ZCorpse>();

			// Hammer door nailing (ANY player with nails: Builder=2 hits/4 nails, others=3 hits/3 nails; NO double-nail refill exploit; #439 #3)
			if ( door.IsValid() && def.Id == "weapon_hammer" && !_meleeIsPrimary && item.ModeFlag == 0 )
			{
				if ( door.IsMetal ) { ply.ChatNotice( "Can't drive nails into a metal door.", ZNotifyTone.Neutral ); _meleeHitConsumed = true; return; }
				bool isBuilder = ply.PlayerData?.Profession == ZProfession.Builder;
				if ( item.MedMode == 0 )
				{
					item.MedMode = 1;
					if ( isBuilder && item.MedPool >= 3f && item.MedPool < 4f ) item.MedPool = 4f;
				}
				if ( item.MedPool >= 1f )
				{
					item.MedPool -= 1f;
					door.AddNail( ply, isBuilder ? 2 : 3 );
					BroadcastMeleeHitstopRpc( true, 0.20f );
					ApplyCameraPunchToOwner( ply, new Angles( 1.8f, 0f, 1.4f ) );
					BroadcastRawSoundRpc( "snd_jack_hmcd_hammerhit.wav", tr.HitPosition, 0.9f, Game.Random.Float( 0.9f, 1.1f ) );
					ply.Inventory.PushSync();
				}
				else ply.ChatNotice( "Out of nails.", ZNotifyTone.Warn );
				_meleeHitConsumed = true;
				return;
			}
			// Hammer nailing ragdoll limbs (finite nails + 16 HU back-surface trace + exact hitPos/boneName; NO double-nail refill exploit; #439 #3)
			if ( bridge.IsValid() && def.Id == "weapon_hammer" && !_meleeIsPrimary && item.ModeFlag == 0 && bridge.OwnerPlayer?.Fake.IsValid() == true )
			{
				bool isBuilder = ply.PlayerData?.Profession == ZProfession.Builder;
				if ( item.MedMode == 0 )
				{
					item.MedMode = 1;
					if ( isBuilder && item.MedPool >= 3f && item.MedPool < 4f ) item.MedPool = 4f;
				}
				if ( item.MedPool < 1f ) { ply.ChatNotice( "Out of nails.", ZNotifyTone.Warn ); _meleeHitConsumed = true; return; }
				var backTr = IgnoreSelf( Scene.Trace.Ray( tr.HitPosition, tr.HitPosition + dir * 16f ), ply )
					.IgnoreGameObjectHierarchy( bridge.GameObject.Root ).WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				if ( !backTr.Hit ) { ply.ChatNotice( "Need a solid surface behind the limb to nail.", ZNotifyTone.Neutral ); _meleeHitConsumed = true; return; }
				ResolveRagdollBodyAndBone( tr, out _, out var nailBone );
				item.MedPool -= 1f;
				bridge.OwnerPlayer.Fake.AddNail( 1f, tr.HitPosition, nailBone );
				// Exact weapon_hammer.lua:346-353: driving a nail through a ragdoll limb deals 15 slash damage
				ZMath.BoneToHitGroupName( nailBone ?? "", out var nailHg );
				bridge.OwnerPlayer.Organism?.ApplyDamage( new ZDamageRequest
				{
					Amount = 15f,
					Type = ZDamageType.Slash,
					Position = tr.HitPosition,
					Origin = e.Position,
					Direction = dir,
					BoneName = nailBone,
					HitGroup = nailHg == ZHitGroup.Generic ? ZHitGroup.Chest : nailHg,
					Attacker = ply.GameObject,
					WeaponId = def.Id,
					Penetration = 3f
				} );
				BroadcastMeleeHitstopRpc( true, 0.20f );
				ApplyCameraPunchToOwner( ply, new Angles( 1.8f, 0f, 1.4f ) );
				BroadcastRawSoundRpc( "snd_jack_hmcd_hammerhit.wav", tr.HitPosition, 0.9f, Game.Random.Float( 0.9f, 1.1f ) );
				ply.Inventory.PushSync();
				_meleeHitConsumed = true;
				return;
			}

			var target = tr.GameObject.GetComponentInParent<ZPlayer>() ?? bridge?.OwnerPlayer;
			bool isSoft = target.IsValid() && target != ply;

			float baseDmg = _meleeIsPrimary
				? (ex?.DamagePrimary > 0.1f ? ex.DamagePrimary : def.MeleeDamage1)
				: (ex?.DamageSecondary > 0.1f ? ex.DamageSecondary : def.MeleeDamage2);
			float dMul = (1f / Math.Clamp( (180f - ply.Organism.Stamina) / 90f, 1f, 1.3f ))
				* Math.Clamp( velLen / 250f, 0.9f, 1.25f )
				* ((ply.Fake?.IsFaked ?? false) ? 0.75f : 1f)
				* GetSlugcatMeleeMul( ply )
				* (ply.Organism.Superfighter ? 5f : 1f)
				* (ply.Organism.BerserkActive ? 1f + ply.Organism.Berserk : 1f);
			float fullDmg = MathF.Max( 1f, baseDmg + Game.Random.Float( -3f, 3f ) ) * dMul;
			float dmg = fullDmg;
			// Exact weapon_melee.lua:1269-1273, 1368-1370: divide by AttackRads * rawActiveLen (unscaled AttackTimeLength) when multi OR (!isSoft && !corpse)
			float rawLenDiv = _meleeRawActiveLen > 0.01f ? _meleeRawActiveLen : _meleeActiveLen;
			if ( multi || (!isSoft && !corpse.IsValid()) ) dmg /= MathF.Max( 1f, MathF.Max( attackRads, 1f ) * rawLenDiv );
			else if ( _meleeIsPrimary ) dmg /= 1.5f;

			// Door breaching (ram 40% instant blast, axe, sledge, crowbar, hatchet, tomahawk) — undivided fullDmg since tick #1 ends swing (#453 #4)!
			if ( door.IsValid() && def.Id is "weapon_ram" or "weapon_hg_axe" or "weapon_hg_sledgehammer"
				or "weapon_hg_crowbar" or "weapon_hg_crowbar_gordon" or "weapon_hatchet" or "weapon_tomahawk" )
			{
				if ( def.Id == "weapon_ram" && Game.Random.Float() < 0.4f )
					door.BlastOpen( dir, 165f );
				else
					door.Kick( ply, fullDmg * 2.5f, dir );
				BroadcastMeleeHitstopRpc( true, 0.20f );
				ApplyCameraPunchToOwner( ply, new Angles( 2.2f, -swingSign * 1.5f, swingSign * 2.4f ) );
				ApplyGunPunchToOwner( ply, new Angles( 2.8f, -swingSign * 1.8f, swingSign * 2.6f ) );
				ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 3.4f, 18f, 0.18f, 160f );
				BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: false, isBlunt: isBlunt, isHeavy: true, isHeadshot: false, isBlocked: false, primaryRawSound: !string.IsNullOrEmpty( ex?.AttackHit ) ? ex.AttackHit : "Canister.ImpactHard", volume: 1.0f );
				_meleeHitConsumed = true;
				return;
			}

			// MultiDmg FX dedup: deal divided slash damage across sweep ticks, but trigger hitstop/punch/shake/SFX only ONCE per target per swing (#453 #4)
			bool playImpactFx = !multi || _meleeFxHitEnts.Add( root );

			if ( isSoft )
			{
				// Exact weapon_melee.lua:955, 1251-1252 — compute backstab (2x) BEFORE BlockingLogic so block stamina drain scales with atkMul;
				// require attacker is genuinely behind target (prevents front/side glances from falsely proccing 2x backstab!)
				var tFwdFlat = target.SyncedEyeAngles.ToRotation().Forward.WithZ( 0f ).Normal;
				var toTargetFlat = (target.WorldPosition - ply.WorldPosition).WithZ( 0f ).Normal;
				bool back = Vector3.Dot( e.Forward, target.SyncedEyeAngles.ToRotation().Forward ) > 0.707f
					&& (toTargetFlat.LengthSquared < 0.01f || Vector3.Dot( toTargetFlat, tFwdFlat ) > 0.25f);
				float atkMul = dMul * (back ? 2f : 1f);
				if ( back ) dmg *= 2f;

				bool blocked = false;
				if ( target.Weapons?.IsBlocking == true )
				{
					var tEye = target.GetEyeTransform().Position;
					var tFwd = target.SyncedEyeAngles.ToRotation().Forward;
					var (lineDist, _, _) = ZMath.DistanceToLine( tEye + tFwd * 100f, tEye, tr.HitPosition );
					if ( lineDist < 12f && Vector3.Dot( tFwd, (e.Position - tEye).Normal ) > 0.35f )
					{
						blocked = true;
						target.Weapons._lastBlockedHitTime = Time.Now;
						if ( Time.Now - target.Weapons.BlockStartTime < 0.5f )
						{
							BroadcastRawSoundRpc( "tasty/empty.wav", tr.HitPosition, 0.95f, 1f );
							target.ChatNotice( "Parried!", ZNotifyTone.Good );
							target.Weapons.ApplyCameraPunchToOwner( target, new Angles( -5f, Game.Random.Float( -4f, 4f ), 0f ) );
							ApplyCameraPunchToOwner( ply, new Angles( -6f, Game.Random.Float( -5f, 5f ), swingSign * 6f ) );
							ApplyGunPunchToOwner( ply, new Angles( -5f, swingSign * 3.5f, 4f ) );
							ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 3.0f, 22f, 0.16f, 130f );
							if ( ply.Controller?.Body.IsValid() == true )
								ply.Controller.Body.Velocity -= e.Forward.WithZ( 0f ).Normal * 85f;
							BroadcastMeleeHitstopRpc( true, 0.20f );
							_meleeHitConsumed = true;
							return;
						}
						float tStam = target.Organism?.Stamina ?? 180f;
						float tMax = MathF.Max( target.Organism?.StaminaMax ?? 180f, 1f );
						// Exact weapon_melee.lua:1011-1035: use attacker/defender DamagePrimary (never post-divided MultiDmg dmg!)
						float defDmg = GetDefenderBlockPrimaryDmg( target );
						float attackerPrimary = ex?.DamagePrimary > 0.1f ? ex.DamagePrimary : MathF.Max( def.MeleeDamage1, 10f );
						float selfDmg = attackerPrimary * 0.2f;
						float bMul = Math.Clamp( (selfDmg / defDmg) / Math.Clamp( tStam / (tMax * 0.66f), 0.1f, 1f ), 0.1f, 1f );
						dmg *= bMul;
						if ( target.Organism.IsValid() && playImpactFx )
							target.Organism.StaminaSubAdd += atkMul * Math.Clamp( selfDmg / defDmg, 0.1f, 1f ) * selfDmg;
						target.Weapons.ApplyCameraPunchToOwner( target, new Angles( -3f, Game.Random.Float( -3f, 3f ), 0f ) );
						ApplyCameraPunchToOwner( ply, new Angles( -1.8f, swingSign * 1.8f, -swingSign * 2.5f ) );
						ApplyGunPunchToOwner( ply, new Angles( -2.2f, swingSign * 2.0f, 2.5f ) );
					}
				}

				var (bone, hg) = ResolveHitGroup( tr, target, ZHitGroup.Chest );
				bool isHeadshot = hg is ZHitGroup.Head or ZHitGroup.Neck;
				bool isHeavyHit = weight >= 1.2f || baseDmg >= 35f || isHeadshot || back;
				// Exact weapon_melee.lua:804: honor PenetrationPrimary/Secondary for BOTH blunt & sharp (incl. 0f for machete pommel shove, 1.1-1.3f bottles/mugs, 5-7f sledge/shovel/ram!)
				float meleePen = ex is not null
					? (_meleeIsPrimary
						? (ex.PenetrationPrimary > 0f ? ex.PenetrationPrimary : (isBlunt ? 2.5f : 7.5f))
						: (def.Id == "weapon_hg_machete" ? 0f : (ex.PenetrationSecondary > 0f ? ex.PenetrationSecondary : (isBlunt ? 2.5f : 5.5f))))
					: (isBlunt ? 2.5f : (_meleeIsPrimary ? 7.5f : 5.5f));
				float painMul = def.Id == "weapon_hg_stunstick"
					? (_meleeIsPrimary ? 2.0f : 1.0f)
					: (ex?.PainMultiplier > 0.01f ? ex.PainMultiplier : def.PainMul);
				float bleedMul = ex?.BleedMultiplier > 0.01f ? ex.BleedMultiplier : def.BleedMul;
				float breakBoneMul = ex?.BreakBoneMul > 0.01f ? ex.BreakBoneMul : def.BreakBoneMul;
				// Exact weapon_melee.lua:1282, 1379: dmginfo:SetDamageForce(trace.Normal * dmg) (5..74, NEVER 1200..16500 fake _forceAccum stun/ragdoll!)
				target.Organism?.ApplyDamage( new ZDamageRequest
				{
					Amount = dmg,
					Type = isBlunt ? ZDamageType.Club : ZDamageType.Slash,
					Position = tr.HitPosition,
					Origin = e.Position,
					Direction = dir,
					Force = dir * dmg,
					BoneName = bone,
					HitGroup = hg,
					Attacker = ply.GameObject,
					WeaponId = def.Id,
					Penetration = meleePen,
					BleedMul = bleedMul,
					PainMul = painMul,
					BreakBoneMul = breakBoneMul,
					FromBack = back,
					IsCurarePoisoned = item.CurarePoisoned
				} );
				if ( item.CurarePoisoned ) item.CurarePoisoned = false;

				// Exact weapon_melee.lua:971-974: flat ground knockback once per swing (gated on playImpactFx so MultiDmg doesn't stack 5x; zero skyward hop!)
				if ( playImpactFx )
				{
					float kbRefDmg = multi ? fullDmg : dmg;
					float kb = (def.Id == "weapon_hg_machete" && !_meleeIsPrimary)
						? 350f
						: (blocked ? 20f : Math.Clamp( kbRefDmg * 5.0f, 20f, 120f ));
					if ( target.Controller?.Body.IsValid() == true )
						target.Controller.Body.Velocity += dir.WithZ( 0f ).Normal * kb;
				}
				if ( !blocked && playImpactFx )
				{
					float vpRefDmg = multi ? fullDmg : dmg;
					float vPitch = -Math.Clamp( vpRefDmg * (isHeadshot ? 0.40f : 0.28f) + (isBlunt ? 2.5f : 1.5f), 3f, 16f );
					float vYaw = Game.Random.Float( -5f, 5f ) * (isHeadshot ? 1.25f : 1f);
					float vRoll = (vYaw >= 0f ? -1f : 1f) * Math.Clamp( vpRefDmg * 0.20f, 2f, 8f );
					target.Weapons?.ApplyCameraPunchToOwner( target, new Angles( vPitch, vYaw, vRoll ) );
					if ( dmg < 4f )
						target.BroadcastGestureAnimRpc( isHeadshot ? "flinch_head_01" : "flinch_stomach_01" );
				}

				if ( playImpactFx )
				{
					// Exact weapon_melee.lua:1201-1244 (#529): hardStop (0.20s freeze + slow heavy pullback) on blocks & AnimAlwaysBack;
					// soft flesh cleave (0.20s heavy/blunt or 0.07s light sharp knife freeze + 0.67x weighted forward cleave) otherwise!
					bool hardStop = blocked || IsMeleeAnimAlwaysBack( def.Id );
					bool isLightKnife = !isBlunt && weight <= 0.4f;
					float hitstop = hardStop ? 0.20f : (isLightKnife ? 0.07f : 0.20f);
					BroadcastMeleeHitstopRpc( hardStop, hitstop );
					if ( !blocked )
					{
						float wScale = Math.Clamp( 0.75f + weight * 0.40f, 0.8f, 1.85f );
						float pKick = (isBlunt ? 3.0f : 1.9f) * wScale * (isHeadshot ? 1.2f : 1f);
						ApplyCameraPunchToOwner( ply, new Angles( pKick, -swingSign * 1.8f * wScale, swingSign * 2.6f * wScale ) );
						ApplyGunPunchToOwner( ply, new Angles( pKick * 1.15f, -swingSign * 2.2f * wScale, swingSign * 3.0f * wScale ) );
						ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, Math.Clamp( (isBlunt ? 2.2f : 1.5f) * wScale, 1.4f, 4.2f ), 22f, isHeavyHit ? 0.15f : 0.11f, 135f );
					}

					// Layered visceral melee flesh/bone/blade SFX (ZMath.PlayMeleeImpactLayered #393; once per target on MultiDmg #453 #4)
					string fleshSfx = blocked ? "Flesh.ImpactSoft"
						: (_meleeIsPrimary
							? (!string.IsNullOrEmpty( ex?.AttackHitFlesh ) ? ex.AttackHitFlesh : (isBlunt ? "Flesh.ImpactHard" : "snd_jack_hmcd_knifestab.wav"))
							: (!string.IsNullOrEmpty( ex?.Attack2HitFlesh ) ? ex.Attack2HitFlesh : (!string.IsNullOrEmpty( ex?.AttackHitFlesh ) ? ex.AttackHitFlesh : (isBlunt ? "Flesh.ImpactHard" : "snd_jack_hmcd_knifestab.wav"))));
					BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: true, isBlunt: isBlunt, isHeavy: isHeavyHit, isHeadshot: isHeadshot, isBlocked: blocked, primaryRawSound: fleshSfx, volume: 1.0f );
				}

				if ( _meleeIsPrimary && ply.Controller?.Body.IsValid() == true )
					ply.Controller.Body.Velocity += e.Forward.WithZ( 0f ).Normal * MathF.Min( baseDmg * 0.5f, 20f );

				HandleMeleeFragileWeaponHit( ply, def, item, tr.HitPosition, isSoft: true );
				// Exact weapon_melee.lua:1196,1310: keep _meleeInAttack true through _meleeActiveEnd so swing follow-through cannot be cut off; gate further hits via _meleeHitConsumed (#522)
				if ( !multi ) _meleeHitConsumed = true;
				return;
			}
			else if ( corpse.IsValid() )
			{
				bool isHeavyHit = weight >= 1.2f || baseDmg >= 35f;
				corpse.OnDamage( new DamageInfo( dmg, ply.GameObject, null )
				{
					Position = tr.HitPosition,
					Origin = e.Position,
					Impulse = dir * Math.Clamp( dmg * 130f, 900f, 5200f )
				} );
				if ( playImpactFx )
				{
					bool hardStop = IsMeleeAnimAlwaysBack( def.Id );
					bool isLightKnife = !isBlunt && weight <= 0.4f;
					float hitstop = hardStop ? 0.20f : (isLightKnife ? 0.07f : 0.20f);
					BroadcastMeleeHitstopRpc( hardStop, hitstop );
					float wScale = Math.Clamp( 0.75f + weight * 0.35f, 0.8f, 1.75f );
					ApplyCameraPunchToOwner( ply, new Angles( (isBlunt ? 2.6f : 1.7f) * wScale, -swingSign * 1.5f * wScale, swingSign * 2.2f * wScale ) );
					ApplyGunPunchToOwner( ply, new Angles( (isBlunt ? 3.2f : 2.1f) * wScale, -swingSign * 1.8f * wScale, swingSign * 2.5f * wScale ) );
					ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, Math.Clamp( 1.6f * wScale, 1.2f, 3.2f ), 20f, 0.12f, 120f );

					string corpseSfx = _meleeIsPrimary
						? (!string.IsNullOrEmpty( ex?.AttackHitFlesh ) ? ex.AttackHitFlesh : (isBlunt ? "Flesh.ImpactHard" : "snd_jack_hmcd_knifestab.wav"))
						: (!string.IsNullOrEmpty( ex?.Attack2HitFlesh ) ? ex.Attack2HitFlesh : (!string.IsNullOrEmpty( ex?.AttackHitFlesh ) ? ex.AttackHitFlesh : (isBlunt ? "Flesh.ImpactHard" : "snd_jack_hmcd_knifestab.wav")));
					BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: true, isBlunt: isBlunt, isHeavy: isHeavyHit, isHeadshot: false, isBlocked: false, primaryRawSound: corpseSfx, volume: 1.0f );
				}

				HandleMeleeFragileWeaponHit( ply, def, item, tr.HitPosition, isSoft: true );
				if ( !multi ) _meleeHitConsumed = true;
				return;
			}
			else
			{
				var lootProp = tr.GameObject?.GetComponentInParent<ZLootProp>();
				if ( lootProp.IsValid() && !lootProp.IsBroken )
					lootProp.TakeDamage( dmg, ply );

				if ( tr.Body is not null && tr.Body.BodyType == PhysicsBodyType.Dynamic )
				{
					float physImp = (def.Id == "weapon_hg_machete" && !_meleeIsPrimary) ? 4200f : Math.Clamp( dmg * 180f, 1000f, 6500f );
					tr.Body.ApplyImpulseAt( tr.HitPosition, dir * physImp );
				}
				if ( playImpactFx )
				{
					// Exact weapon_melee.lua:1202-1222 (#529): ALL solid wall/world/prop hits hard-stop 0.20s at contact apex then slowly pull back (never clipping through walls!)
					BroadcastMeleeHitstopRpc( true, 0.20f );
					float wScale = Math.Clamp( 0.7f + weight * 0.35f, 0.75f, 1.7f );
					ApplyCameraPunchToOwner( ply, new Angles( 1.2f * wScale, -swingSign * 1.1f * wScale, swingSign * 1.6f * wScale ) );
					ApplyGunPunchToOwner( ply, new Angles( 1.6f * wScale, -swingSign * 1.4f * wScale, swingSign * 2.0f * wScale ) );
					string surf = tr.Surface?.ResourceName?.ToLowerInvariant() ?? "";
					if ( weight >= 1.2f || surf.Contains( "metal" ) || surf.Contains( "concrete" ) || surf.Contains( "rock" ) || surf.Contains( "brick" ) )
						ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastPrefabFxRpc( ZModels.FxSparks, tr.HitPosition, ZBallistics.SafeLookAt( tr.Normal ), 0.45f, weight >= 1.4f ? 0.7f : 0.45f, Guid.Empty );
					if ( weight >= 0.8f )
						ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, Math.Clamp( 1.6f * wScale, 1.2f, 3.6f ), 18f, 0.14f, 140f );

					string worldSfx = _meleeIsPrimary
						? (!string.IsNullOrEmpty( ex?.AttackHit ) ? ex.AttackHit : (isBlunt ? "Canister.ImpactHard" : "Concrete.ImpactHard"))
						: (!string.IsNullOrEmpty( ex?.Attack2Hit ) ? ex.Attack2Hit : (!string.IsNullOrEmpty( ex?.AttackHit ) ? ex.AttackHit : (isBlunt ? "Canister.ImpactHard" : "Concrete.ImpactHard")));
					BroadcastMeleeImpactFxRpc( tr.HitPosition, isFlesh: false, isBlunt: isBlunt, isHeavy: weight >= 1.2f, isHeadshot: false, isBlocked: false, primaryRawSound: worldSfx, volume: 0.9f );
				}

				HandleMeleeFragileWeaponHit( ply, def, item, tr.HitPosition, isSoft: false );
				if ( !multi ) { _meleeHitConsumed = true; return; }
				return;
			}
		}
	}

	private void HandleMeleeFragileWeaponHit( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, Vector3 hitPos, bool isSoft )
	{
		switch ( def.Id )
		{
			case "weapon_hg_bottle":
				if ( Game.Random.Float() < 0.5f )
				{
					BroadcastRawSoundRpc( $"physics/glass/glass_pottery_break{Game.Random.Int( 1, 4 )}.wav", hitPos, 0.85f, 1f );
					ply.Inventory.RemoveItem( item );
					ply.Inventory.Give( "weapon_hg_bottlebroken", equip: true );
					_meleeInAttack = false;
					_meleeHitConsumed = false;
				}
				break;
			case "weapon_hg_bottlebroken":
				if ( Game.Random.Int( 1, isSoft ? 30 : 10 ) == 1 )
				{
					BroadcastRawSoundRpc( $"physics/glass/glass_pottery_break{Game.Random.Int( 1, 4 )}.wav", hitPos, 0.8f, 1.1f );
					ply.Inventory.RemoveItem( item );
					_meleeInAttack = false;
					_meleeHitConsumed = false;
				}
				break;
			case "weapon_hg_mug":
				BroadcastRawSoundRpc( $"physics/glass/glass_pottery_break{Game.Random.Int( 1, 4 )}.wav", hitPos, 0.85f, 1.1f );
				ply.Inventory.RemoveItem( item );
				_meleeInAttack = false;
				_meleeHitConsumed = false;
				break;
			case "weapon_brick":
				item.ModeFlag++;
				if ( item.ModeFlag >= 20 )
				{
					BroadcastRawSoundRpc( "Concrete.ImpactHard", hitPos, 0.85f, 0.85f );
					ply.Inventory.RemoveItem( item );
					_meleeInAttack = false;
					_meleeHitConsumed = false;
				}
				break;
			case "weapon_hg_glassshard":
				ply.Organism?.AddWound( 1.5f, "hand_R", hitPos, false, null, Vector3.Up );
				if ( Game.Random.Int( 1, isSoft ? 10 : 5 ) == 1 )
				{
					BroadcastRawSoundRpc( $"physics/glass/glass_pottery_break{Game.Random.Int( 1, 4 )}.wav", hitPos, 0.75f, 1.2f );
					ply.Inventory.RemoveItem( item );
					_meleeInAttack = false;
					_meleeHitConsumed = false;
				}
				break;
		}
	}

	// =========================================================================
	// Exact weapon_hg_grenade_tpik pin pull / NoSpoon auto-cook / spoon eject / HL2 tick
	// =========================================================================
	private void ResetGrenadeState()
	{
		GrenadeShowPin = true;
		GrenadeShowSpoon = true;
		GrenadeShowBody = true;
		GrenadeReady = false;
		GrenadeLowThrow = false;
		GrenadeSpoonReleased = false;
		GrenadePinReadyAt = 0f;
		_nextHl2CookTick = 0f;
		_armedPipebombFuse = 0f;
		_armedGrenadeItem = null;
		_armedGrenadeId = "";
	}

	private void ReleaseGrenadeSpoon( ZPlayer ply, string wid )
	{
		if ( GrenadeSpoonReleased ) return;
		GrenadeSpoonReleased = true;
		GrenadeShowSpoon = false;
		IsCookingGrenade = true;
		CookStartTime = Time.Now;
		_nextHl2CookTick = Time.Now + 0.35f;
		// Roll erratic 2..7s pipebomb fuse ONCE on ignition so cooked throws never re-roll (#439 #9)
		_armedPipebombFuse = wid == "weapon_hg_pipebomb_tpik" ? Game.Random.Float( 2.0f, 7.0f ) : 0f;

		var e = ply.GetEyeTransform();
		if ( !IsNoSpoonGrenade( wid ) && wid is not ("weapon_hg_snowball" or "weapon_hg_bugbait") )
		{
			BroadcastRawSoundRpc( "weapons/m67/m67_spooneject.wav", e.Position, 0.75f, Game.Random.Float( 0.96f, 1.04f ) );
			if ( IsUzrgGrenade( wid ) )
			{
				BroadcastRawSoundRpc( "snd_jack_spoonfling.ogg", e.Position, 0.7f, 1f );
				BroadcastRawSoundRpc( "m9/m9_fp.wav", e.Position, 0.45f, 2.0f );
			}
			SpawnGrenadeSpoonProp( ply, wid );
		}
		else if ( wid is "weapon_hg_molotov_tpik" or "weapon_hg_pipebomb_tpik" or "weapon_hg_smokenade_tpik" )
		{
			BroadcastRawSoundRpc( "weapons/molotov/handling/molotov_ignite.wav", e.Position, 0.75f, 1f );
		}
	}

	private void SpawnGrenadeSpoonProp( ZPlayer ply, string wid )
	{
		if ( !Networking.IsHost || !Scene.IsValid() || !ply.IsValid() ) return;
		var e = ply.GetEyeTransform();
		var pos = e.Position + e.Forward * 14f + e.Right * 5f - e.Up * 3f;
		var vel = e.Right * 65f + Vector3.Up * 40f + ply.GetVelocity() * 0.5f;
		ZThrownSpoon.Spawn( Scene, pos, vel, wid );
	}

	private void TickGrenadeState( ZPlayer ply, ZWeaponDef def )
	{
		if ( def?.Category != ZWeaponCategory.Grenade ) return;
		if ( !GrenadeReady && GrenadePinReadyAt > 0f && Time.Now >= GrenadePinReadyAt )
		{
			GrenadeReady = true;
			GrenadeShowPin = false;
			GrenadePinReadyAt = 0f;
			// NoSpoon grenades (Molotov/Pipebomb/Smoke) ignite & auto-cook on pullback completion! (#141 item 1)
			if ( IsNoSpoonGrenade( def.Id ) )
				ReleaseGrenadeSpoon( ply, def.Id );
		}

		// HL2 frag ticks audibly while cooking in hand (weapon_hg_hl2nade_tpik.lua:163-176)
		if ( IsCookingGrenade && def.Id == "weapon_hg_hl2nade_tpik" && Time.Now >= _nextHl2CookTick )
		{
			float rem = MathF.Max( 0f, GetGrenadeFuse( def.Id ) - (Time.Now - CookStartTime) );
			_nextHl2CookTick = Time.Now + 0.5f * MathF.Max( rem / 4.5f, 0.5f );
			BroadcastRawSoundRpc( "weapons/grenade/tick1.wav", ply.GetEyeTransform().Position, 0.7f, 1f );
		}
	}

	private void StartGrenadePull( ZPlayer ply, bool low )
	{
		if ( _pendingRemoveGrenadeItem is not null ) return;
		string wid = ply.Inventory?.ActiveWeaponId ?? "";
		bool isOneHand = wid is "weapon_hg_snowball" or "weapon_hg_bugbait";
		if ( GrenadeReady || GrenadePinReadyAt > 0f )
		{
			// Opposite mouse button while ready releases spoon & starts cooking!
			if ( !isOneHand && GrenadeReady && !GrenadeSpoonReleased && low != GrenadeLowThrow )
				ReleaseGrenadeSpoon( ply, wid );
			return;
		}
		// Exact grenade_tpik.lua:371,549: require both hands & 2s pull cooldown (except snowballs/bugbait)
		if ( !isOneHand && (ply.Organism.LArmAmputated || ply.Organism.RArmAmputated) )
		{
			ply.ChatNotice( "Need both hands to pull the pin!", ZNotifyTone.Neutral );
			return;
		}
		if ( Time.Now < _grenadePullCdUntil ) return;

		_armedGrenadeItem = ply.Inventory?.ActiveItem;
		_armedGrenadeId = wid;
		GrenadeLowThrow = low;
		// Exact Lua callback timing (weapon_hg_grenade_tpik.lua:136-146, weapon_hg_molotov_tpik.lua:117-125, weapon_tpik_base.lua:555):
		// Standard M67/F1/RGD5/Type59/Flashbang: 1.5s anim, ReadyToThrow at 1.5 - 0.8 = 0.70s (never cancels if released after pin pulls!)
		// Molotov/Pipebomb/Smoke: 1.5s anim, ReadyToThrow/ignite at 1.5 - 0.5 = 1.00s
		// HL2 Frag: 0.40s anim, ReadyToThrow at 0.32s; Snowball/Bugbait: 0.25s anim, ReadyToThrow at 0.16s
		(float pullDur, float animDur) = wid switch
		{
			"weapon_hg_snowball" or "weapon_hg_bugbait" => (0.16f, 0.25f),
			"weapon_hg_hl2nade_tpik" => (0.32f, 0.40f),
			"weapon_hg_molotov_tpik" or "weapon_hg_pipebomb_tpik" or "weapon_hg_smokenade_tpik" => (1.00f, 1.50f),
			_ => (0.70f, 1.50f)
		};
		GrenadePinReadyAt = Time.Now + pullDur;
		_grenadePullCdUntil = Time.Now + (isOneHand ? 0.4f : 2.0f);
		BroadcastWeaponAnimRpc( low ? "pullbacklow" : "pullbackhigh", animDur, false, false, 0.04f );

		var pos = ply.GetEyeTransform().Position;
		if ( IsNoSpoonGrenade( wid ) )
		{
			BroadcastRawSoundRpc( "weapons/molotov/handling/molotov_lighter_open.wav", pos, 0.65f, 1f );
			BroadcastRawSoundRpc( "weapons/molotov/handling/molotov_lighter_strike.wav", pos, 0.7f, 1f );
		}
		else if ( !isOneHand )
		{
			BroadcastRawSoundRpc( "weapons/m67/handling/m67_pinpull.wav", pos, 0.72f, Game.Random.Float( 0.96f, 1.04f ) );
		}
	}

	private bool TryReinsertGrenadePin( ZPlayer ply )
	{
		if ( !GrenadeReady || GrenadeSpoonReleased ) return false;
		string wid = !string.IsNullOrEmpty( _armedGrenadeId ) ? _armedGrenadeId : (ply.Inventory?.ActiveWeaponId ?? "");
		if ( IsNoSpoonGrenade( wid ) || wid is "weapon_hg_snowball" or "weapon_hg_bugbait" ) return false;
		BroadcastWeaponAnimRpc( GrenadeLowThrow ? "pullbacklow" : "pullbackhigh", 1.4f, false, true, 0.05f );
		ResetGrenadeState();
		_grenadePullCdUntil = Time.Now + 0.25f;
		ply.ChatNotice( "Pin reinserted.", ZNotifyTone.Neutral );
		return true;
	}

	// =========================================================================
	// Grappling Hook (weapon_grapplinghook.lua — throw, anchor, winch LMB, slack RMB, release R; #439 #4)
	// =========================================================================
	private void HandleGrappleHookInput( ZPlayer ply, bool secondary )
	{
		var e = ply.GetEyeTransform();
		if ( _activeGrappleHook.IsValid() )
		{
			if ( !secondary )
			{
				if ( _activeGrappleHook.IsAnchored )
				{
					// Pull taut + brief wall kick-off (weapon_grapplinghook.lua:93-108)
					float curDist = (ply.WorldPosition + Vector3.Up * 42f).Distance( _activeGrappleHook.WorldPosition );
					_grappleDist = Math.Clamp( MathF.Min( _grappleDist, curDist ) - 28f, 48f, 1600f );
					var wallTr = IgnoreSelf( Scene.Trace.Ray( e.Position, e.Position + e.Forward * 60f ), ply )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
					if ( wallTr.Hit && ply.Controller?.Body.IsValid() == true )
						ply.Controller.Body.Velocity -= e.Forward.WithZ( 0f ).Normal * 240f;
					ApplyCameraPunchToOwner( ply, new Angles( 1.5f, 0f, 0f ) );
				}
				NextFireTime = Time.Now + 0.2f;
			}
			else
			{
				_grappleDist = Math.Clamp( _grappleDist + 65f, 48f, 1600f );
				ply.Organism.StaminaSubAdd += 1f;
				ApplyCameraPunchToOwner( ply, new Angles( -1f, 0f, 0f ) );
				NextFireTime = Time.Now + 0.35f;
			}
			return;
		}

		if ( secondary ) return;
		NextFireTime = Time.Now + 0.45f;
		var desiredPos = e.Position + e.Forward * 24f;
		var tr = IgnoreSelf( Scene.Trace.Ray( e.Position, desiredPos ), ply )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		var spawnPos = tr.Hit ? (tr.HitPosition - e.Forward * 4f) : desiredPos;
		_activeGrappleHook = ZGrappleHookEntity.Spawn( Scene, spawnPos, e.Rotation, e.Forward * 1050f + ply.GetVelocity() * 0.5f, ply );
		_grappleDist = 1500f;
		ply.BroadcastGestureAnimRpc( "gesture_item_throw" );
		BroadcastRawSoundRpc( "weapons/slam/throw.wav", e.Position, 0.78f, 0.82f );
		ApplyCameraPunchToOwner( ply, new Angles( 3f, 0f, 0f ) );
	}

	private void TickGrappleHook( ZPlayer ply, ZWeaponDef def, bool faked )
	{
		if ( !_activeGrappleHook.IsValid() ) return;
		if ( def?.Id != "weapon_grapplinghook" )
		{
			ReleaseGrappleHook( ply, silent: true );
			return;
		}
		var hookPos = _activeGrappleHook.WorldPosition;
		var chestPos = faked ? (ply.Fake?.GetPelvisPosition() ?? ply.WorldPosition) : (ply.WorldPosition + Vector3.Up * 42f);
		float dist = chestPos.Distance( hookPos );
		if ( dist > 1750f )
		{
			ReleaseGrappleHook( ply, silent: false );
			return;
		}
		if ( !_activeGrappleHook.IsAnchored ) return;

		if ( _grappleDist > 1400f )
			_grappleDist = Math.Clamp( dist + 16f, 48f, 1600f );

		if ( ply.NetInputAttack1 )
		{
			_grappleDist = MathF.Max( 48f, _grappleDist - 195f * Time.Delta );
			ply.Organism.StaminaSubAdd += 3.5f * Time.Delta;
			if ( Time.Now >= _nextGrappleSfx )
			{
				_nextGrappleSfx = Time.Now + 0.45f;
				BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", chestPos, 0.4f, Game.Random.Float( 0.92f, 1.08f ) );
			}
		}
		else if ( ply.NetInputAttack2 )
		{
			_grappleDist = Math.Clamp( _grappleDist + 185f * Time.Delta, 48f, 1600f );
			ply.Organism.StaminaSubAdd += 1.2f * Time.Delta;
		}

		// Rope spring + pendulum velocity constraint (weapon_grapplinghook.lua:328-344)
		float slack = dist - _grappleDist;
		if ( slack > 0f && dist > 1f )
		{
			var dir = (hookPos - chestPos) / dist;
			if ( !faked && ply.Controller?.Body.IsValid() == true )
			{
				var vel = ply.Controller.Body.Velocity;
				float radial = Vector3.Dot( vel, dir );
				if ( radial < 0f ) vel -= dir * radial * 0.75f;
				float pullSpd = Math.Clamp( slack * 9.5f, 0f, 240f );
				vel += dir * pullSpd * Math.Clamp( Time.Delta * 14f, 0.12f, 0.65f );
				// Counteract gravity gently while winching upward off ground
				if ( dir.z > 0.15f && ply.NetInputAttack1 )
					vel += Vector3.Up * (580f * Time.Delta);
				if ( vel.Length > 720f ) vel = vel.Normal * 720f;
				ply.Controller.Body.Velocity = vel;
			}
			else if ( faked && ply.Fake?.GetBoneBody( "spine_2" ) is { IsValid: true } fBody )
			{
				fBody.ApplyImpulse( dir * Math.Clamp( slack * 120f, 0f, 1800f ) );
			}
		}
	}

	private void ReleaseGrappleHook( ZPlayer ply, bool silent = false )
	{
		bool hadHook = _activeGrappleHook.IsValid();
		if ( hadHook )
		{
			_activeGrappleHook.GameObject.Destroy();
			_activeGrappleHook = null;
		}
		_grappleDist = 320f;
		if ( hadHook && !silent && ply.IsValid() )
		{
			BroadcastRawSoundRpc( "pwb2/weapons/matebahomeprotection/mateba_cloth.wav", ply.GetEyeTransform().Position, 0.5f, 1.1f );
			ply.ChatNotice( "Grappling hook retrieved.", ZNotifyTone.Neutral );
		}
	}
}

/// <summary>
/// Networked grappling hook projectile & client rope renderer (weapon_grapplinghook.lua; #439 #4).
/// Anchors solidly on first world hit; draws a clean LineRenderer rope on all clients.

public sealed partial class ZGrappleHookEntity
{
	public static ZGrappleHookEntity Spawn( Scene scene, Vector3 pos, Rotation rot, Vector3 vel, ZPlayer owner )
	{
		if ( !Networking.IsHost || !scene.IsValid() || !owner.IsValid() ) return null;
		var go = new GameObject( true, "ZGrappleHook" );
		go.Tags.Add( "projectile" );
		go.WorldPosition = pos;
		go.WorldRotation = rot;
		go.WorldScale = 0.8f;

		go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<SphereCollider>();
		col.Radius = 3.5f;
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 1.2f;
		rb.Velocity = vel;
		rb.AngularVelocity = rot.Right * 12f;

		var hook = go.AddComponent<ZGrappleHookEntity>();
		hook.OwnerPlayerId = owner.GameObject.Id;
		hook._spawnedAt = Time.Now;

		// NetworkSpawn BEFORE ApplyVisual so Network.Active is accurate for FixMissingMaterials (Vulkan safety #447 #12)
		go.NetworkSpawn( true, null );
		hook.ApplyVisual();
		return hook;
	}

	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || IsAnchored ) return;
		if ( Time.Now - _spawnedAt < 0.03f ) return;
		var otherGo = collision.Other.GameObject;
		if ( otherGo.IsValid() && OwnerPlayerId != Guid.Empty && otherGo.Root.Id == OwnerPlayerId ) return;

		IsAnchored = true;
		var rb = GetComponent<Rigidbody>();
		if ( rb.IsValid() )
		{
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
			rb.MotionEnabled = false;
		}
		WorldPosition = collision.Contact.Point + collision.Contact.Normal * 1.5f;
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition,
			"mount://gmod/sound/physics/metal/metal_solid_impact_bullet2.wav.vsnd", ZSounds.ImpactMetal, 0.85f, 0.95f, 1400f );
		var ownerPly = Scene.Directory.FindByGuid( OwnerPlayerId )?.GetComponent<ZPlayer>();
		ownerPly?.ChatNotice( "Grappling hook anchored! [LMB] climb, [RMB] slack, [R] release.", ZNotifyTone.Good );
	}

	private void Server_OnUpdate()
	{
		if ( Networking.IsHost && !IsAnchored && Time.Now - _spawnedAt > 4.0f )
		{
			GameObject.Destroy();
			return;
		}
		if ( !Application.IsDedicatedServer && _rope.IsValid() )
		{
			var ownerGo = OwnerPlayerId != Guid.Empty ? Scene.Directory.FindByGuid( OwnerPlayerId ) : null;
			var ownerPly = ownerGo?.GetComponent<ZPlayer>();
			if ( ownerPly.IsValid() )
			{
				var handPos = ownerPly.Fake?.IsFaked == true
					? ownerPly.Fake.GetPelvisPosition()
					: (ownerPly.TryGetBoneWorld( "ValveBiped.Bip01_R_Hand", out var rh, out _ ) ? rh.Position : (ownerPly.WorldPosition + Vector3.Up * 44f));
				_rope.Enabled = true;
				_rope.VectorPoints = [handPos, WorldPosition];
			}
			else
			{
				_rope.Enabled = false;
			}
		}
	}
}

/// <summary>
/// Physical thrown melee / shuriken projectile (exact ent_throwable parity):
/// synced WeaponId + WorldModelExchange/ModelScale + FixMissingMaterials on all clients,
/// deals velocity-scaled Club/Slash damage, preserves CurarePoisoned, shatters glass/mugs,
/// and reliably converts into a recoverable ZWorldPickup on impact or slow settle (#439 #5, #440 #7, #447 #11, #453 #8).

public sealed partial class ZThrownMeleeProp
{
	private readonly record struct ThrownMeleeConfig(
		Rotation ModelRotOffset,
		Vector3 ColliderScale,
		Vector3 ColliderCenter,
		bool FlyStraight,
		Vector3 SpinInEyeSpace,
		float EmbedPullback );

	private static ThrownMeleeConfig GetThrownMeleeConfig( string weaponId )
	{
		if ( IsSpearWeapon( weaponId ) )
		{
			return new ThrownMeleeConfig(
				Rotation.Identity,
				new Vector3( 36f, 2.6f, 2.6f ),
				new Vector3( 14f, 0f, 0f ),
				FlyStraight: true,
				SpinInEyeSpace: Vector3.Zero,
				EmbedPullback: 20f );
		}

		return weaponId switch
		{
			"weapon_tomahawk" => new ThrownMeleeConfig(
				Rotation.From( 0f, 0f, 90f ),
				new Vector3( 10f, 3.0f, 14f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 0f, 19f, 0f ),
				EmbedPullback: 2f ),
			"weapon_hatchet" => new ThrownMeleeConfig(
				Rotation.Identity,
				new Vector3( 8f, 3.0f, 14f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 0f, 18f, 0f ),
				EmbedPullback: 2f ),
			"weapon_hg_glassshard" or "weapon_hg_glassshard_taped" => new ThrownMeleeConfig(
				Rotation.From( 0f, 0f, 90f ),
				new Vector3( 6f, 2.2f, 9f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 0f, 20f, 0f ),
				EmbedPullback: 1f ),
			"weapon_brick" => new ThrownMeleeConfig(
				Rotation.Identity,
				new Vector3( 8f, 4f, 2.5f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 3.5f, 14f, 0f ),
				EmbedPullback: 0f ),
			"weapon_hg_bottle" => new ThrownMeleeConfig(
				Rotation.Identity,
				new Vector3( 4f, 4f, 12f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 0f, 16f, 0f ),
				EmbedPullback: 0f ),
			"weapon_hg_mug" => new ThrownMeleeConfig(
				Rotation.Identity,
				new Vector3( 5f, 6.5f, 5.5f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 0f, 15f, 4f ),
				EmbedPullback: 0f ),
			_ => new ThrownMeleeConfig(
				Rotation.Identity,
				new Vector3( 10f, 3.5f, 3.5f ),
				Vector3.Zero,
				FlyStraight: false,
				SpinInEyeSpace: new Vector3( 0f, 15f, 0f ),
				EmbedPullback: 1.5f )
		};
	}

	public static void Spawn( Scene scene, ZWeaponItem item, ZWeaponDef def, Vector3 pos, Rotation rot, Vector3 vel, ZPlayer owner, bool isSharp, bool shatters, float baseDamage = 0f, float penetration = 0f, float maxSpeed = 0f )
	{
		if ( !Networking.IsHost || !scene.IsValid() || item is null || def is null ) return;
		var cfg = GetThrownMeleeConfig( def.Id );
		var flightRot = vel.LengthSquared > 1f ? ZBallistics.SafeLookAt( vel.Normal ) : rot;

		var go = new GameObject( true, $"ZThrown_{def.Id}" );
		go.Tags.Add( "debris" );
		go.WorldPosition = pos;
		go.WorldRotation = cfg.FlyStraight ? flightRot : (rot * cfg.ModelRotOffset);

		go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = cfg.ColliderScale;
		col.Center = cfg.ColliderCenter;
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = Math.Clamp( def.Weight, 0.4f, 4f );
		rb.Velocity = vel;
		if ( cfg.FlyStraight )
		{
			rb.AngularVelocity = Vector3.Zero;
			rb.AngularDamping = 4f;
		}
		else
		{
			rb.AngularVelocity = rot * cfg.SpinInEyeSpace;
		}

		var prop = go.AddComponent<ZThrownMeleeProp>();
		prop.WeaponId = def.Id;
		prop.ItemJson = Json.Serialize( item );
		prop.BaseDamage = baseDamage > 0.1f ? baseDamage : MathF.Max( def.MeleeDamage1, 15f );
		prop.Penetration = penetration > 0.01f ? penetration : (isSharp ? 5f : 1f);
		prop.MaxSpeed = maxSpeed > 100f ? maxSpeed : MathF.Max( vel.Length, 1100f );
		prop.IsSharp = isSharp;
		prop.Shatters = shatters;
		prop.CurarePoisoned = item.CurarePoisoned;
		prop.Attacker = owner?.GameObject;
		prop._spawnedAt = Time.Now;
		prop._embedPullback = cfg.EmbedPullback;

		// NetworkSpawn BEFORE ApplyVisual so remote clients receive synced WeaponId & FixMissingMaterials sees Network.Active (#439 #5, #447 #12)
		go.NetworkSpawn( true, null );
		prop.ApplyVisual();
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || _resolved ) return;
		if ( IsLodged )
		{
			if ( LodgedTargetId != Guid.Empty )
			{
				var targetGo = Scene?.Directory?.FindByGuid( LodgedTargetId );
				if ( !targetGo.IsValid() || targetGo.IsDestroyed )
				{
					_resolved = true;
					ConvertToPickup( WorldPosition + Vector3.Up * 2f, Vector3.Zero );
				}
			}
			return;
		}
		var rb = GetComponent<Rigidbody>();
		if ( IsSpearWeapon( WeaponId ) && !_hasBounced && rb.IsValid() && rb.Velocity.LengthSquared > 120f * 120f )
		{
			var targetRot = ZBallistics.SafeLookAt( rb.Velocity.Normal );
			WorldRotation = Rotation.Slerp( WorldRotation, targetRot, Math.Clamp( Time.Delta * 18f, 0f, 1f ) );
			rb.AngularVelocity = Vector3.Zero;
		}
		float age = Time.Now - _spawnedAt;
		if ( Shatters )
		{
			if ( age >= 12f ) { _resolved = true; GameObject.Destroy(); }
			return;
		}
		if ( age < 0.35f ) return;
		if ( age >= 12f || (rb.IsValid() && rb.Velocity.Length < 35f) )
		{
			_resolved = true;
			ConvertToPickup( WorldPosition + Vector3.Up * 2f, rb.IsValid() ? rb.Velocity * 0.5f : Vector3.Zero );
		}
	}

	private void LodgeIntoTarget( GameObject targetGo, Vector3 hitPos, Vector3 hitDir, Rotation impactRot, bool isStaticWorld )
	{
		var safeDir = ZLodgingUtil.IsFinite( hitDir ) && hitDir.LengthSquared > 0.001f ? hitDir.Normal : Vector3.Forward;
		if ( isStaticWorld || !targetGo.IsValid() || targetGo.IsDestroyed )
		{
			LodgedTargetId = Guid.Empty;
			LodgedBoneName = "";
			LodgedLocalPos = hitPos + safeDir * (1.4f - _embedPullback);
			LodgedLocalRot = impactRot;
		}
		else
		{
			var (bn, lPos, lRot) = ZLodgingServerUtil.ComputeBoneLodging( targetGo, hitPos, safeDir, impactRot, _embedPullback );
			LodgedTargetId = targetGo.Id;
			LodgedBoneName = bn;
			LodgedLocalPos = lPos;
			LodgedLocalRot = lRot;
		}

		IsLodged = true;
		ZLodgingServerUtil.SwapTagsToLodged( GameObject );
		UpdateLodgedTransform();
	}

	public static void TransferLodgedToCorpse( Guid playerId, Guid corpseId )
	{
		if ( !Networking.IsHost || playerId == Guid.Empty || corpseId == Guid.Empty ) return;
		foreach ( var w in All )
		{
			if ( w.IsValid() && w.IsLodged && w.LodgedTargetId == playerId )
			{
				w.LodgedTargetId = corpseId;
				w._cachedTargetGuid = Guid.Empty;
				w._cachedTargetGo = null;
				w.UpdateLodgedTransform();
			}
		}
	}

	public static void DetachAllLodgedFrom( Guid targetId )
	{
		if ( !Networking.IsHost || targetId == Guid.Empty ) return;
		foreach ( var w in All )
		{
			if ( w.IsValid() && w.IsLodged && w.LodgedTargetId == targetId )
			{
				w._resolved = true;
				w.ConvertToPickup( w.WorldPosition + Vector3.Up * 2f, Vector3.Zero );
			}
		}
	}

	public bool TryPickup( ZPlayer ply )
	{
		if ( !Networking.IsHost || !IsLodged || !ply.IsValid() || !ply.Inventory.IsValid() ) return false;
		if ( ply.WorldPosition.Distance( WorldPosition ) > 105f ) return false;

		if ( LodgedTargetId != Guid.Empty )
		{
			var targetGo = Scene?.Directory?.FindByGuid( LodgedTargetId );
			var targetPly = targetGo?.GetComponent<ZPlayer>() ?? targetGo?.GetComponentInParent<ZPlayer>();
			if ( targetPly.IsValid() && targetPly.Organism.IsValid() && targetPly.Organism.Alive )
			{
				var pullDir = (ply.GetEyeTransform().Position - WorldPosition).Normal;
				ZLodgingServerUtil.ApplyPullOutDamage( Scene, targetPly, WorldPosition, pullDir, ply.GameObject, WeaponId );
			}
		}

		ZWeaponItem item = null;
		try { if ( !string.IsNullOrEmpty( ItemJson ) ) item = Json.Deserialize<ZWeaponItem>( ItemJson ); } catch { }
		item ??= ZWeaponItem.Create( WeaponId );
		if ( item is not null )
		{
			item.CurarePoisoned = CurarePoisoned;
			ply.Inventory.Give( WeaponId, 0, equip: false, customItem: item );
		}
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.GunFoley, 0.55f, 1f );
		_resolved = true;
		GameObject.Destroy();
		return true;
	}

	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _resolved || IsLodged ) return;
		if ( Time.Now - _spawnedAt < 0.03f ) return;
		var otherGo = collision.Other.GameObject;
		if ( Attacker.IsValid() && otherGo.IsValid() && otherGo.Root == Attacker.Root ) return;

		var rb = GetComponent<Rigidbody>();
		float speed = MathF.Max( MathF.Abs( collision.Contact.NormalSpeed ), rb?.Velocity.Length ?? 0f );
		var hitPos = collision.Contact.Point;
		var hitDir = (rb?.Velocity ?? Vector3.Forward).Normal;
		if ( hitDir.LengthSquared < 0.01f ) hitDir = -collision.Contact.Normal;
		var impactRot = IsSpearWeapon( WeaponId ) ? ZBallistics.SafeLookAt( hitDir ) : WorldRotation;

		var target = otherGo?.GetComponentInParent<ZPlayer>() ?? otherGo?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		// Exact ent_throwable/init.lua:46,59: Speed >= 400 HU/s deals BaseDamage * Clamp(Speed / MaxSpeed, 0, 1) with real hitgroup resolution!
		if ( target.IsValid() && target.GameObject != Attacker && speed >= 400f )
		{
			float dmg = BaseDamage * Math.Clamp( speed / MathF.Max( MaxSpeed, 400f ), 0f, 1f );
			ZHitGroup hitHg = ZHitGroup.Chest;
			string hitBone = "spine_2";
			if ( !(target.Fake?.IsFaked ?? false) )
			{
				float relZ = hitPos.z - target.WorldPosition.z;
				float crouchOff = target.IsCrouching ? 18f : 0f;
				if ( relZ > 54f - crouchOff ) { hitHg = ZHitGroup.Head; hitBone = "head"; }
				else if ( relZ > 34f - crouchOff * 0.5f ) { hitHg = ZHitGroup.Chest; hitBone = "spine_2"; }
				else if ( relZ > 22f - crouchOff * 0.3f ) { hitHg = ZHitGroup.Stomach; hitBone = "pelvis"; }
				else { hitHg = ZHitGroup.LeftLeg; hitBone = "leg_lower_L"; }
			}
			ZWeaponExactData.TryGet( WeaponId, out var tEx );
			var tDef = ZWeaponDatabase.Get( WeaponId );
			target.Organism?.ApplyDamage( new ZDamageRequest
			{
				Amount = dmg,
				Type = IsSharp ? ZDamageType.Slash : ZDamageType.Club,
				Position = hitPos,
				Origin = hitPos - hitDir * 24f,
				Direction = hitDir,
				Force = hitDir * MathF.Min( dmg * 20f, 600f ),
				BoneName = hitBone,
				HitGroup = hitHg,
				Attacker = Attacker,
				WeaponId = WeaponId,
				Penetration = Penetration,
				BleedMul = tEx?.BleedMultiplier > 0.01f ? tEx.BleedMultiplier : (tDef?.BleedMul ?? 1f),
				PainMul = tEx?.PainMultiplier > 0.01f ? tEx.PainMultiplier : (tDef?.PainMul ?? 1f),
				BreakBoneMul = tEx?.BreakBoneMul > 0.01f ? tEx.BreakBoneMul : (tDef?.BreakBoneMul ?? 1f),
				IsCurarePoisoned = CurarePoisoned
			} );
			CurarePoisoned = false;
			if ( Shatters )
			{
				_resolved = true;
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( hitPos, $"mount://gmod/sound/physics/glass/glass_pottery_break{Game.Random.Int( 1, 4 )}.wav.vsnd", ZSounds.ImpactConcrete, 0.85f, 1f, 1400f );
				GameObject.Destroy();
				return;
			}
			if ( IsSharp )
			{
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( hitPos, ZSounds.ImpactFlesh, 0.8f, 1f );
				LodgeIntoTarget( target.GameObject, hitPos, hitDir, impactRot, isStaticWorld: false );
				return;
			}
			_resolved = true;
			ConvertToPickup( hitPos, -hitDir * 40f );
			return;
		}

		var hitCorpse = otherGo?.GetComponentInParent<ZCorpse>();
		if ( IsSharp && !Shatters && speed >= 400f && hitCorpse.IsValid() )
		{
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( hitPos, ZSounds.ImpactFlesh, 0.72f, 0.96f );
			ZGameManager.Current?.BroadcastBloodImpact( hitPos, -hitDir, hitDir, BaseDamage );
			LodgeIntoTarget( hitCorpse.GameObject, hitPos, hitDir, impactRot, isStaticWorld: false );
			return;
		}

		if ( IsSharp && !Shatters && speed >= 400f )
		{
			var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
			hub?.BroadcastSound3DRpc( hitPos, ZSounds.ImpactMetal, 0.65f, 1.08f );
			hub?.BroadcastSparkBurstRpc( hitPos, ZBallistics.SafeLookAt( collision.Contact.Normal ), 0.4f, false, 0.35f );
			var hitDoor = otherGo?.GetComponentInParent<ZDoor>();
			if ( hitDoor.IsValid() )
			{
				LodgeIntoTarget( hitDoor.GameObject, hitPos, hitDir, impactRot, isStaticWorld: false );
				return;
			}
			var otherRb = otherGo?.GetComponentInParent<Rigidbody>();
			if ( otherRb.IsValid() && otherRb.MotionEnabled )
			{
				LodgeIntoTarget( otherRb.GameObject, hitPos, hitDir, impactRot, isStaticWorld: false );
				return;
			}
			LodgeIntoTarget( null, hitPos, hitDir, impactRot, isStaticWorld: true );
			return;
		}

		_hasBounced = true;
		if ( speed > 220f )
		{
			_resolved = true;
			if ( Shatters )
			{
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( hitPos, $"mount://gmod/sound/physics/glass/glass_pottery_break{Game.Random.Int( 1, 4 )}.wav.vsnd", ZSounds.ImpactConcrete, 0.85f, 1f, 1400f );
				GameObject.Destroy();
				return;
			}
			ConvertToPickup( hitPos + collision.Contact.Normal * 3f, collision.Contact.Normal * 35f );
		}
	}

	private void ConvertToPickup( Vector3 pos, Vector3 vel )
	{
		ZWeaponItem item = null;
		try { if ( !string.IsNullOrEmpty( ItemJson ) ) item = Json.Deserialize<ZWeaponItem>( ItemJson ); } catch { }
		item ??= ZWeaponItem.Create( WeaponId );
		if ( item is not null )
		{
			item.CurarePoisoned = CurarePoisoned;
			ZWorldPickup.SpawnWeapon( Scene, item, pos, vel );
		}
		GameObject.Destroy();
	}
}

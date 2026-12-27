using Sandbox.Physics;

namespace ZCity;

public sealed partial class ZFakeRagdoll
{
	public void QueueBoneForce( string boneName, Vector3 force, float duration = 0.25f )
	{
		if ( !Networking.IsHost ) return;
		if ( !IsFinite( force ) ) return;
		float dur = MathF.Max( duration, 0.05f );
		float now = Time.Now;
		for ( int i = 0; i < _queuedForces.Count; i++ )
		{
			if ( string.Equals( _queuedForces[i].Bone, boneName, StringComparison.OrdinalIgnoreCase ) )
			{
				var e = _queuedForces[i];
				float restFrac = Math.Clamp( (e.Until - now) / MathF.Max( e.Duration, 0.05f ), 0f, 1f );
				_queuedForces[i] = (boneName, e.Force * restFrac + force, now + MathF.Min( dur, 0.5f ), dur);
				return;
			}
		}
		_queuedForces.Add( (boneName, force, now + dur, dur) );
	}

	/// <summary>
	/// Exact weapon_ducttape.lua:174-193: per-bone duct-tape weld to static world OR dynamic prop.
	/// Default strip strength = 1.0f (5 struggle attempts at -0.2f each; 9000 first strip, 10500 subsequent).
	/// </summary>
	public void AddDuctTape( float amount = 1f, Vector3? hitPos = null, string boneName = null, PhysicsBody anchorBody = null, GameObject anchorObj = null )
	{
		if ( !Networking.IsHost ) return;
		PruneDeadConstraints( _tapeConstraints );
		float stripAmt = MathF.Max( amount, 0.1f );
		if ( !IsFaked ) return;

		var (rb, resolvedBone) = ResolveTargetBoneBody( hitPos, boneName );
		if ( !rb.IsValid() || rb.PhysicsBody is null ) return;

		// Reinforce existing tape constraint on the same bone, or create a new per-bone constraint
		var existing = _tapeConstraints.FirstOrDefault( c => string.Equals( c.BoneName, resolvedBone, StringComparison.OrdinalIgnoreCase ) );
		if ( existing is not null && existing.Joint is not null )
		{
			existing.Strength += stripAmt;
			float reinforce = (500f + 2f * 100f) * 15f * 10f; // 10500 scaled
			try { existing.Joint.Strength = reinforce; } catch { }
			return;
		}

		bool first = _tapeConstraints.Count == 0;
		float strength = (500f + (first ? 1f : 2f) * 100f) * 15f; // 9000 / 10500
		TryPinRagdollBone( rb, resolvedBone, hitPos, anchorBody, anchorObj, strength * 10f, stripAmt, _tapeConstraints, isNail: false );
	}

	/// <summary>
	/// Exact weapon_hammer.lua:138-194, 344-355: per-bone nail pin (9000 first nail + 3000 per extra nail on that bone,
	/// 15 slash dmg when driven live, supports both static world and dynamic prop backing).
	/// </summary>
	public void AddNail( float amount = 1f, Vector3? hitPos = null, string boneName = null, PhysicsBody anchorBody = null, GameObject anchorObj = null )
	{
		if ( !Networking.IsHost ) return;
		PruneDeadConstraints( _nailConstraints );
		float nailAmt = MathF.Max( amount, 0.1f );
		if ( !IsFaked ) return;

		var ply = Player;
		if ( ply.IsValid() && ply.Organism is { Alive: true } org )
		{
			var pos = hitPos.HasValue && IsFinite( hitPos.Value ) ? hitPos.Value : GetPelvisPosition();
			org.ApplyDamage( new ZDamageRequest
			{
				Amount = 15f,
				Type = ZDamageType.Slash,
				Position = pos,
				HitGroup = ZHitGroup.Chest,
				Penetration = 15f,
				WeaponId = "weapon_hammer"
			} );
			if ( !IsValid || !IsFaked ) return;
		}

		var (rb, resolvedBone) = ResolveTargetBoneBody( hitPos, boneName );
		if ( !rb.IsValid() || rb.PhysicsBody is null ) return;

		var existing = _nailConstraints.FirstOrDefault( c => string.Equals( c.BoneName, resolvedBone, StringComparison.OrdinalIgnoreCase ) );
		if ( existing is not null && existing.Joint is not null )
		{
			existing.Strength += nailAmt;
			int count = Math.Max( 1, (int)MathF.Ceiling( existing.Strength ) );
			float strength = 9000f + (count - 1) * 3000f;
			try { existing.Joint.Strength = strength * 12f; } catch { }
			return;
		}

		int initialCount = Math.Max( 1, (int)MathF.Ceiling( nailAmt ) );
		float initStrength = 9000f + (initialCount - 1) * 3000f;
		TryPinRagdollBone( rb, resolvedBone, hitPos, anchorBody, anchorObj, initStrength * 12f, nailAmt, _nailConstraints, isNail: true );
	}

	public string ResolvePhysicsBodyBone( PhysicsBody body, Vector3 hitPos )
	{
		if ( !RagdollPhysics.IsValid() || RagdollPhysics.Bodies is null ) return null;
		if ( body is not null )
		{
			foreach ( var part in RagdollPhysics.Bodies )
			{
				if ( part.Component.IsValid() && part.Component.PhysicsBody == body )
					return FindBoneNameByIndex( RagdollPhysics.Model, part.Bone );
			}
		}
		var (_, bn) = ResolveTargetBoneBody( hitPos, null );
		return bn;
	}

	private (Rigidbody Rb, string BoneName) ResolveTargetBoneBody( Vector3? hitPos, string boneName )
	{
		if ( !RagdollPhysics.IsValid() ) return (null, "spine_2");
		if ( !string.IsNullOrEmpty( boneName ) )
		{
			var direct = GetBoneBody( boneName );
			if ( direct.IsValid() ) return (direct, ZValveBipedRetarget.ToValveBoneName( boneName ));
		}
		if ( hitPos.HasValue && IsFinite( hitPos.Value ) )
		{
			Rigidbody bestRb = null;
			int bestBoneIdx = -1;
			float bestD2 = float.MaxValue;
			foreach ( var part in RagdollPhysics.Bodies )
			{
				if ( !part.Component.IsValid() ) continue;
				float d2 = part.Component.WorldPosition.DistanceSquared( hitPos.Value );
				if ( d2 < bestD2 ) { bestD2 = d2; bestRb = part.Component; bestBoneIdx = part.Bone; }
			}
			if ( bestRb.IsValid() )
			{
				string resolved = FindBoneNameByIndex( RagdollPhysics.Model, bestBoneIdx ) ?? "spine_2";
				return (bestRb, resolved);
			}
		}
		var fallback = GetBoneBody( "spine_2" ) ?? GetBoneBody( "pelvis" );
		return (fallback, fallback.IsValid() ? "ValveBiped.Bip01_Spine2" : "spine_2");
	}

	private static string FindBoneNameByIndex( Model mdl, int idx )
	{
		if ( mdl is null || idx < 0 ) return null;
		foreach ( var b in mdl.Bones.AllBones )
			if ( b.Index == idx ) return b.Name;
		return null;
	}

	private void TryPinRagdollBone(
		Rigidbody rb,
		string boneName,
		Vector3? hitPos,
		PhysicsBody explicitAnchorBody,
		GameObject explicitAnchorObj,
		float strength,
		float initialStrengthAmt,
		List<RestraintConstraint> bucket,
		bool isNail )
	{
		if ( !RagdollPhysics.IsValid() || !rb.IsValid() || Scene?.PhysicsWorld?.Body is null ) return;
		var pb = rb.PhysicsBody;
		if ( pb is null || !IsFinite( pb.MassCenter ) || !IsFinite( pb.Rotation ) ) return;

		var anchorPos = (hitPos.HasValue && IsFinite( hitPos.Value )) ? hitPos.Value : pb.MassCenter;
		// Keep nail/tape pin within 3 HU of bone MassCenter so it never creates a rigid wall-lever torque spike
		anchorPos = pb.MassCenter + ClampLen( anchorPos - pb.MassCenter, 3f );
		PhysicsBody anchorBody = explicitAnchorBody;
		GameObject anchorObj = explicitAnchorObj;

		// If caller didn't pass an explicit anchor body, probe 12u around the bone for a dynamic prop or world backing
		if ( anchorBody is null && Scene.IsValid() )
		{
			var probe = Scene.Trace.Sphere( 10f, anchorPos, anchorPos + Vector3.Down * 6f )
				.IgnoreGameObjectHierarchy( RagdollObject )
				.WithoutTags( "player", "effect", "trigger", "pickup", "noclip" ).Run();
			if ( probe.Hit && probe.Body is not null && probe.Body != pb )
			{
				anchorBody = probe.Body;
				anchorObj = probe.GameObject;
			}
		}

		bool anchorIsWorld = anchorBody is null || anchorBody.BodyType == PhysicsBodyType.Static || anchorBody == Scene.PhysicsWorld.Body;
		PhysicsBody targetBody = anchorIsWorld ? Scene.PhysicsWorld.Body : anchorBody;
		if ( targetBody is null || targetBody == pb ) return;

		try
		{
			// Pivoting BallSocket with Collisions=true keeps nailed/taped bones outside walls & floors cleanly
			var j = PhysicsJoint.CreateBallSocket(
				PhysicsPoint.World( pb, anchorPos ),
				PhysicsPoint.World( targetBody, anchorPos ) );
			if ( j is null ) return;
			j.Strength = strength;
			j.Friction = 0.25f;
			j.Collisions = true;
			var entry = new RestraintConstraint
			{
				BoneName = boneName,
				HitPos = anchorPos,
				AnchorBody = anchorIsWorld ? null : targetBody,
				AnchorObject = anchorIsWorld ? null : anchorObj,
				AnchorIsWorld = anchorIsWorld,
				Joint = j,
				Strength = initialStrengthAmt,
				IsNail = isNail
			};
			j.OnBreak += () =>
			{
				if ( !IsValid || !Networking.IsHost ) return;
				bucket.Remove( entry );
			};
			bucket.Add( entry );
		}
		catch { }
	}

	private static void PruneDeadConstraints( List<RestraintConstraint> bucket )
	{
		for ( int i = bucket.Count - 1; i >= 0; i-- )
		{
			var c = bucket[i];
			bool dead = c is null || c.Joint is null || c.Strength <= 0f;
			if ( !dead && !c.AnchorIsWorld && (c.AnchorBody is null || (c.AnchorObject is not null && !c.AnchorObject.IsValid())) )
				dead = true;
			if ( !dead )
			{
				try { dead = c.Joint.Body1 is null || c.Joint.Body2 is null; }
				catch { dead = true; }
			}
			if ( dead )
			{
				if ( c?.Joint is not null ) { try { c.Joint.Remove(); } catch { } }
				bucket.RemoveAt( i );
			}
		}
	}

	private static void RemoveConstraintList( List<RestraintConstraint> list )
	{
		for ( int i = 0; i < list.Count; i++ )
			try { list[i]?.Joint?.Remove(); } catch { }
		list.Clear();
	}

	/// <summary>
	/// Knife secondary restraint cut (weapon_melee.lua / weapon_hammer.lua:317-372):
	/// Cuts DUCT TAPE ONLY — knives NEVER cut nails (nails require Hammer Mode 2 TryPullNail).
	/// </summary>
	public bool TryCutRestraint( float amount = 1f )
	{
		if ( !Networking.IsHost ) return false;
		PruneDeadConstraints( _tapeConstraints );
		if ( _tapeConstraints.Count == 0 ) return false;
		var target = _tapeConstraints[_tapeConstraints.Count - 1];
		target.Strength = MathF.Max( 0f, target.Strength - MathF.Max( amount, 0.1f ) );
		if ( target.Strength <= 0.001f )
		{
			try { target.Joint?.Remove(); } catch { }
			_tapeConstraints.Remove( target );
		}
		return true;
	}

	/// <summary>
	/// Hammer Mode 2 (Claw) nail extraction (weapon_hammer.lua:317-372):
	/// Pulls 1 nail from the nearest pinned bone (or last nailed bone) and returns true so caller refunds 1 nail.
	/// </summary>
	public bool TryPullNail( Vector3? nearPos = null )
	{
		if ( !Networking.IsHost ) return false;
		PruneDeadConstraints( _nailConstraints );
		if ( _nailConstraints.Count == 0 ) return false;

		int bestIdx = _nailConstraints.Count - 1;
		if ( nearPos.HasValue && IsFinite( nearPos.Value ) )
		{
			float bestD2 = float.MaxValue;
			for ( int i = 0; i < _nailConstraints.Count; i++ )
			{
				float d2 = _nailConstraints[i].HitPos.DistanceSquared( nearPos.Value );
				if ( d2 < bestD2 ) { bestD2 = d2; bestIdx = i; }
			}
		}

		var c = _nailConstraints[bestIdx];
		c.Strength = MathF.Max( 0f, c.Strength - 1f );
		if ( c.Strength <= 0.001f )
		{
			try { c.Joint?.Remove(); } catch { }
			_nailConstraints.RemoveAt( bestIdx );
		}
		else
		{
			int rem = Math.Max( 1, (int)MathF.Ceiling( c.Strength ) );
			try { c.Joint.Strength = (9000f + (rem - 1) * 3000f) * 12f; } catch { }
		}
		return true;
	}

	public void BreakNeck()
	{
		if ( !Networking.IsHost || IsNeckBroken ) return;
		var ply = Player;
		var org = ply?.Organism;
		if ( !org.IsValid() ) return;
		IsNeckBroken = true;
		org.Spine3 = 1f;
		var headPos = GetHeadTransform().Position;
		BroadcastRagdollSfxRpc( 0, headPos, 0.9f, Game.Random.Float( 0.95f, 1.05f ) );
		if ( RagdollPhysics.IsValid() )
		{
			var headRb = GetBoneBody( "head" );
			var spineRb = GetBoneBody( "spine_2" ) ?? GetBoneBody( "ValveBiped.Bip01_Spine2" );
			if ( headRb.IsValid() && spineRb.IsValid() )
				CreateAnatomicalBrokenNeckJoint( RagdollPhysics, headRb, spineRb, IsValveRagdoll, ref _neckJoint );
		}
		if ( org.Alive )
		{
			org.LastDeathCause = "Broken neck";
			org.ApplyDamage( new ZDamageRequest
			{
				Amount = 250f,
				Type = ZDamageType.Crush,
				Position = headPos,
				HitGroup = ZHitGroup.Neck,
				Penetration = 20f
			} );
			if ( IsValid && org.IsValid() && org.Alive && !org.GodMode )
				org.KillOrganism();
		}
	}

	public void BreakHandGrab( bool left )
	{
		if ( !IsValid || !Networking.IsHost ) return;
		if ( left )
		{
			IsGrabbingLeft = false;
			_leftGrabBody = null;
			_leftGrabObj = null;
			_leftGrabIsWorld = false;
			_leftGrabIsKeyframed = false;
			_leftGrabNormal = Vector3.Up;
			_leftGrabLocalAnchor = Vector3.Zero;
			_leftGrabDoor = null;
			_leftChokeTarget = null;
			RemoveJoint( ref _leftWeld );
		}
		else
		{
			IsGrabbingRight = false;
			_rightGrabBody = null;
			_rightGrabObj = null;
			_rightGrabIsWorld = false;
			_rightGrabIsKeyframed = false;
			_rightGrabNormal = Vector3.Up;
			_rightGrabLocalAnchor = Vector3.Zero;
			_rightGrabDoor = null;
			_rightChokeTarget = null;
			RemoveJoint( ref _rightWeld );
		}
		if ( !IsGrabbingLeft || !IsGrabbingRight || _leftChokeTarget != _rightChokeTarget )
		{
			_chokingTarget = null;
			_playedChokeSfx = false;
			_notifiedChokeOtrub = false;
		}
	}

	/// <summary>
	/// Authentic Z-City fake-ragdoll recoil impulse (sh_spray.lua:152-167): kicks ValveBiped.Bip01_R_Hand
	/// directly along -muzzleDir (never sledding Pelvis across the floor!) with a subtle shoulder thump on Spine2
	/// scaled gently by sqrt(pellets) so pistols, rifles, and shotguns feel crisp and controllable in Fake.
	/// </summary>
	public void ApplyRecoilImpulse( Vector3 muzzleFwd, float weaponForce, int pellets = 1 )
	{
		if ( !Networking.IsHost || !IsFaked ) return;
		float f = float.IsFinite( weaponForce ) ? MathF.Max( weaponForce, 0f ) : 0f;
		if ( f <= 0.001f ) return;
		var dir = (IsFinite( muzzleFwd ) && muzzleFwd.LengthSquared > 1e-6f) ? muzzleFwd.Normal : Vector3.Forward;
		int count = Math.Clamp( pellets, 1, 24 );
		float pelletScale = MathF.Sqrt( count );

		var rhPb = GetBonePhysicsBody( "hand_R" );
		if ( rhPb is not null )
		{
			var rhImp = -dir * MathF.Min( f, 85f ) * 5f * RecoilHandScale * MathF.Min( pelletScale, 2.2f );
			if ( IsFinite( rhImp ) ) { rhPb.Sleeping = false; rhPb.ApplyImpulse( ClampLen( rhImp, 75f ) ); }
		}

		var spinePb = GetBonePhysicsBody( "spine_2" );
		if ( spinePb is not null )
		{
			float spineMul = f >= 140f ? 2.4f : 1.35f;
			var spImp = -dir * MathF.Min( f, 160f ) * spineMul * pelletScale;
			if ( IsFinite( spImp ) ) { spinePb.Sleeping = false; spinePb.ApplyImpulse( ClampLen( spImp, 240f ) ); }
		}
	}

	public void ToggleFake( bool involuntary = false )
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) return;
		if ( !involuntary && Time.Now < _fakeCooldown ) return;
		if ( ZGameManager.Current?.IsPlayersFrozen == true ) return;

		if ( IsFaked ) TryExitFake( forced: false );
		else EnterFake( involuntary );
	}

	public void EnterFake( bool involuntary = false, Vector3? extraImpulse = null )
	{
		if ( !Networking.IsHost || IsFaked ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.BodyRenderer.IsValid() ) return;

		DestroyOldRagdoll();
		ReleaseGrabs();
		RemoveJoint( ref _cuffWeld );
		RemoveJoint( ref _neckJoint );
		RemoveConstraintList( _nailConstraints );
		RemoveConstraintList( _tapeConstraints );
		_hitBones.Clear();
		_hadHeadHidden = false;
		_hadTpikR = false;
		_hadTpikL = false;
		_wasCurledL = false;
		_wasCurledR = false;
		_jumpedFake = false;
		_isFastCollision = false;
		_handsStunUntil = 0f;
		_nextLowStamWarn = 0f;
		_lastImpactTime = Time.Now;
		// Capture live standing velocity STRICTLY BEFORE setting IsFaked = true (ZPlayer.GetVelocity checks Fake.IsFaked!)
		// Falls back across Controller.Velocity -> Body.Velocity -> Host position-derivative _trackedStandingVel (remote clients).
		Vector3 rawVel = ply.GetVelocity();
		if ( !IsFinite( rawVel ) || rawVel.LengthSquared < 1f )
		{
			if ( ply.Controller.IsValid() && IsFinite( ply.Controller.Velocity ) && ply.Controller.Velocity.LengthSquared > 1f )
				rawVel = ply.Controller.Velocity;
			else if ( ply.Controller.IsValid() && ply.Controller.Body.IsValid() && IsFinite( ply.Controller.Body.Velocity ) && ply.Controller.Body.Velocity.LengthSquared > 1f )
				rawVel = ply.Controller.Body.Velocity;
			else if ( _lastStandingTime > 0f && Time.Now - _lastStandingTime <= 0.12f && IsFinite( _trackedStandingVel ) && _trackedStandingVel.LengthSquared > 1f )
				rawVel = _trackedStandingVel;
		}
		var initVel = IsFinite( rawVel ) ? ClampLen( rawVel, 2500f ) : Vector3.Zero;

		UnfakeStartTime = 0f;
		IsNeckBroken = false;
		IsTasedActive = false;
		IsFaked = true;
		_enteredAt = Time.Now;
		_fakeCooldown = Time.Now + 1.0f;
		_pendingInitVel = initVel;
		_pendingInitExtraImpulse = extraImpulse;
		_pendingInitVelCheck = initVel.LengthSquared > 25f;

		_savedFlashlight = ply.FlashlightOn;
		if ( ply.FlashlightOn ) ply.FlashlightOn = false;

		if ( ply.Organism.IsValid() )
		{
			var orgInit = ply.Organism;
			float baseP = (orgInit.Pain > 50f || orgInit.Blood < 2900f || orgInit.O2 < 5f) ? 0.3f
				: (orgInit.Pain > 20f || orgInit.Blood < 4200f || orgInit.O2 < 10f) ? 0.5f : 1f;
			Power = Math.Clamp( baseP * orgInit.Consciousness, 0f, 1f );
			_nextPowerUpdate = Time.Now + 0.1f;
		}

		bool useValve = ply.HasGModBody && ply.GModBodyRenderer.IsValid() && ply.GModBodyRenderer.Model is not null;
		var src = useValve ? ply.GModBodyRenderer : ply.BodyRenderer;
		IsValveRagdoll = useValve;

		var go = new GameObject( true, $"FakeRag_{ply.RpName}" );
		go.Tags.Add( "ragdoll" );
		go.Tags.Add( "fakeragdoll" );
		go.Tags.Add( "ragdoll_pass" );
		float spawnYaw = ply.Retarget.IsValid() ? ply.Retarget.GoalFeetYaw : ply.SyncedEyeAngles.yaw;
		go.WorldTransform = new Transform(
			IsFinite( ply.WorldPosition ) ? ply.WorldPosition : Vector3.Zero,
			Rotation.FromYaw( float.IsFinite( spawnYaw ) ? spawnYaw : 0f ) );

		var smr = go.AddComponent<SkinnedModelRenderer>();
		smr.Model = src.Model;
		smr.UseAnimGraph = false;
		smr.CreateBoneObjects = true;
		smr.RenderType = ModelRenderer.ShadowRenderType.On;
		ZPlayer.CopyAppearanceOverrides( src, smr );

		foreach ( var child in src.GameObject.Children )
		{
			if ( !child.IsValid() || !child.Enabled || !child.Tags.Has( "clothing" ) ) continue;
			// On ValveBiped bodies, ZPlayer owns & live-retargets ArmorBM_*, AccBM_*, BandageOverlay, and TeamBandOverlay
			// onto Fake.RagdollRenderer (so bandaging/equipping armor while faked updates live with zero duplicate overlays!).
			if ( useValve && (child.Name.StartsWith( "ArmorBM_", StringComparison.Ordinal )
				|| child.Name.StartsWith( "AccBM_", StringComparison.Ordinal )
				|| child.Name == "BandageOverlay"
				|| child.Name == "TeamBandOverlay") )
				continue;
			var cSrc = child.GetComponent<SkinnedModelRenderer>();
			if ( !cSrc.IsValid() || cSrc.Model is null ) continue;
			var cGo = new GameObject( true, child.Name ) { Parent = go };
			cGo.Tags.Add( "clothing" );
			var cSmr = cGo.AddComponent<SkinnedModelRenderer>();
			cSmr.Model = cSrc.Model;
			cSmr.UseAnimGraph = false;
			cSmr.BoneMergeTarget = smr;
			cSmr.MaterialGroup = cSrc.MaterialGroup;
			cSmr.RenderType = ModelRenderer.ShadowRenderType.On;
			ZPlayer.CopyAppearanceOverrides( cSrc, cSmr );
		}

		var mp = go.AddComponent<ModelPhysics>();
		mp.Model = smr.Model;
		mp.Renderer = smr;
		// NEVER pass copyVelocities: true — CopyBonesFrom on 1P SetBoneOverride/SmoothUnfake renderer injects
		// bogus finite-difference linear & angular velocities that can detonate Rubikon ragdoll joints!
		mp.CopyBonesFrom( src, false );
		if ( useValve ) ApplyIdealValveRagdollMasses( mp );

		// Reset ALL bone object scales (including non-physics Head1 children shrunk to 0.001f in 1P)
		SanitizeRagdollBoneObjects( smr );

		var bridge = go.AddComponent<ZRagdollBridge>();
		bridge.OwnerPlayer = ply;
		bridge.OwnerPlayerId = ply.GameObject.Id;
		bridge.CopyAppearanceFrom( ply );

		go.NetworkSpawn( true, null );
		// Re-apply ideal ValveBiped masses AFTER NetworkSpawn so Rubikon bodies never revert to heavy raw capsule volume masses
		if ( useValve ) ApplyIdealValveRagdollMasses( mp );

		// Initialize Head1 rotation aligned cleanly with player's view angles via exact model-bind rotation
		var initHeadRot = ComputeBoneWorldTargetRotation( mp.Model, useValve ? "ValveBiped.Bip01_Head1" : "head", ply.SyncedEyeAngles.ToRotation(), isSpineFallback: false );
		InitializeRagdollBodies( mp, smr, go, initVel, fakeBones: null, isValve: useValve, overrideHeadRot: IsFinite( initHeadRot ) ? initHeadRot : null );

		// Attach impact relays & distribute optional extra impulse across bodies
		float totalMass = 0f;
		var boneNamesByIdx = new Dictionary<int, string>();
		if ( mp.Model is not null )
			foreach ( var b in mp.Model.Bones.AllBones ) boneNamesByIdx[b.Index] = b.Name ?? "";

		foreach ( var part in mp.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			var pb = part.Component.PhysicsBody;
			if ( pb is not null && float.IsFinite( pb.Mass ) && pb.Mass > 0.001f )
				totalMass += pb.Mass;
		}
		if ( totalMass < 1f ) totalMass = MathF.Max( mp.Mass, 1f );

		foreach ( var part in mp.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			string bn = boneNamesByIdx.TryGetValue( part.Bone, out var foundBn ) ? foundBn : "spine_2";
			ZMath.BoneToHitGroupName( bn, out var hg );
			var relay = part.Component.GameObject.GetComponent<ZFakeRagdollImpactRelay>()
				?? part.Component.GameObject.AddComponent<ZFakeRagdollImpactRelay>();
			relay.OwnerFake = this;
			relay.BoneName = bn;
			relay.HitGroup = hg;

			var pb = part.Component.PhysicsBody;
			if ( pb is not null && extraImpulse.HasValue && IsFinite( extraImpulse.Value ) )
				pb.ApplyImpulse( ClampLen( extraImpulse.Value * (pb.Mass / totalMass), 4000f ) );
		}
		GuardCrazyPhysics( mp );

		RagdollObject = go;
		RagdollPhysics = mp;
		RagdollRenderer = smr;
		RagdollObjectId = go.Id;

		// Disable collisions on already-amputated limb physics bodies
		if ( useValve && ply.Organism.IsValid() )
		{
			DisableAmputatedBody( ply.Organism.LArmAmputated, "ValveBiped.Bip01_L_Forearm", "ValveBiped.Bip01_L_Hand" );
			DisableAmputatedBody( ply.Organism.RArmAmputated, "ValveBiped.Bip01_R_Forearm", "ValveBiped.Bip01_R_Hand" );
			DisableAmputatedBody( ply.Organism.LLegAmputated, "ValveBiped.Bip01_L_Calf", "ValveBiped.Bip01_L_Foot" );
			DisableAmputatedBody( ply.Organism.RLegAmputated, "ValveBiped.Bip01_R_Calf", "ValveBiped.Bip01_R_Foot" );
		}

		// Drain buffered AddForceRag impulses with exact 0.25s linear decay (sv_tier_0.lua:195-206)
		DrainQueuedForces();

		// Handcuffs weld behind pelvis (weapon_handcuffs.lua:104-129)
		_cuffActive = false;
		SyncedHandcuffed = ply.Organism?.Handcuffed == true;
		if ( SyncedHandcuffed )
			EnsureHandcuffWeld( ply.Organism );

		ply.SetStandingVisible( false );
		ply.Inventory?.EnforceFakeHolster();
		if ( ply.Organism?.Otrub == true )
			ply.Inventory?.DropActive( gentle: true );

		// Broadcast body fall + clothes foley to all clients (#176)
		BroadcastRagdollSfxRpc( 1, ply.WorldPosition + Vector3.Up * 24f, involuntary ? 0.80f : 0.48f, Game.Random.Float( 0.94f, 1.06f ) );
		UpdateSyncedTransforms();
	}

	private void DrainQueuedForces()
	{
		if ( _queuedForces.Count == 0 ) return;
		float now = Time.Now;
		for ( int i = 0; i < _queuedForces.Count; i++ )
		{
			var e = _queuedForces[i];
			float frac = Math.Clamp( (e.Until - now) / MathF.Max( e.Duration, 0.05f ), 0f, 1f );
			if ( frac <= 0.001f ) continue;
			var pb = GetBonePhysicsBody( e.Bone ) ?? GetBonePhysicsBody( "spine_2" );
			if ( pb is not null && IsFinite( e.Force ) )
			{
				pb.Sleeping = false;
				pb.ApplyImpulse( ClampLen( e.Force * frac * VPhysImpulseScale, 4500f ) );
			}
		}
		_queuedForces.Clear();
	}

	private void EnsureHandcuffWeld( ZOrganism org )
	{
		if ( !Networking.IsHost ) return;
		bool want = org is { Handcuffed: true, LArmAmputated: false, RArmAmputated: false };
		SyncedHandcuffed = org?.Handcuffed == true && IsFaked;
		if ( want && !_cuffActive )
		{
			var lh = GetBonePhysicsBody( "hand_L" );
			var rh = GetBonePhysicsBody( "hand_R" );
			var pel = GetBonePhysicsBody( "pelvis" );
			if ( lh is not null && rh is not null && pel is not null && IsFinite( pel.MassCenter ) && IsFinite( pel.Rotation ) )
			{
				var wantBack = pel.MassCenter - pel.Rotation.Right * 6f;
				// Sphere-trace pelvis -> behind-back so falling supine against a wall/floor NEVER embeds cuffed wrists in concrete!
				var back = wantBack;
				if ( Scene.IsValid() )
				{
					var cTr = Scene.Trace.Sphere( 2.0f, pel.MassCenter, wantBack )
						.IgnoreGameObjectHierarchy( RagdollObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run();
					if ( cTr.Hit && IsFinite( cTr.EndPosition ) )
						back = cTr.EndPosition + cTr.Normal * 0.4f;
				}
				var pelVel = IsFinite( pel.Velocity ) ? ClampLen( pel.Velocity, 1000f ) : Vector3.Zero;
				if ( IsFinite( lh.MassCenter ) ) lh.Position += ClampLen( back - lh.MassCenter, 16f );
				if ( IsFinite( rh.MassCenter ) ) rh.Position += ClampLen( back - rh.MassCenter, 16f );
				lh.Velocity = rh.Velocity = pelVel;
				lh.AngularVelocity = rh.AngularVelocity = Vector3.Zero;
				try
				{
					var cuffPivot = (lh.MassCenter + rh.MassCenter) * 0.5f;
					var bs = PhysicsJoint.CreateBallSocket(
						PhysicsPoint.World( rh, cuffPivot ),
						PhysicsPoint.World( lh, cuffPivot ) );
					if ( bs is not null )
					{
						bs.Strength = 0f;
						bs.Friction = 0.25f;
						bs.Collisions = false;
						bs.OnBreak += () => { _cuffWeld = null; _cuffActive = false; };
						_cuffWeld = bs;
					}
					_cuffActive = _cuffWeld is not null;
				}
				catch { }
			}
		}
		else if ( !want && _cuffActive )
		{
			RemoveJoint( ref _cuffWeld );
			_cuffActive = false;
		}
	}

	private void DisableAmputatedBody( bool amputated, params string[] bones )
	{
		if ( !amputated ) return;
		foreach ( var b in bones )
		{
			var rb = GetBoneBody( b );
			if ( !rb.IsValid() ) continue;
			rb.MassOverride = 0.1f;
			rb.Tags.Add( "effect" );
			rb.Tags.Add( "noclip" );
			if ( rb.PhysicsBody is not null ) rb.PhysicsBody.EnableSolidCollisions = false;
		}
	}

	public bool TryExitFake( bool forced = false )
	{
		if ( !Networking.IsHost || !IsFaked ) return false;
		var ply = Player;
		if ( !ply.IsValid() ) return false;

		if ( !forced )
		{
			if ( !ply.Organism.IsValid() ) return false;
			if ( !ply.Organism.CanFakeUp( out var reason ) )
			{
				if ( !string.IsNullOrEmpty( reason ) && reason is not ("dead" or "unconscious" or "incapacitated" or "stunned") )
					ply.Notify( reason, ZNotifyTone.Warn, 3f, "cantfakeup", 2f );
				return false;
			}
			if ( ply.Organism.FencingUntil > Time.Now ) return false;
			if ( ply.Organism.TaseredUntil > Time.Now ) return false;
			var curPelVel = GetPelvisVelocity();
			if ( IsFinite( curPelVel ) && curPelVel.Length > 200f ) return false;

			// Exact weapon_hammer.lua:197-240 per-bone nail struggle (20 tries per nail, 1/3 chance of 15 slash dmg)
			PruneDeadConstraints( _nailConstraints );
			if ( _nailConstraints.Count > 0 )
			{
				var c = _nailConstraints[_nailConstraints.Count - 1];
				c.Strength = Math.Max( 0f, c.Strength - 0.05f );
				_fakeCooldown = Time.Now + 1.0f;
				if ( Game.Random.Int( 1, 3 ) == 1 )
				{
					ply.Organism.ApplyDamage( new ZDamageRequest
					{
						Amount = 15f,
						Type = ZDamageType.Slash,
						Position = IsFinite( c.HitPos ) ? c.HitPos : GetPelvisPosition(),
						HitGroup = ZHitGroup.Chest,
						Penetration = 5f,
						WeaponId = "weapon_hammer"
					} );
					if ( !IsValid || !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub || !IsFaked )
						return false;
				}
				if ( c.Strength <= 0.001f )
				{
					try { c.Joint?.Remove(); } catch { }
					_nailConstraints.Remove( c );
				}
				if ( _nailConstraints.Count > 0 )
				{
					ply.Notify( "I'm nailed down! Tearing free...", ZNotifyTone.Danger, 2.5f );
					return false;
				}
				ply.Notify( "Ripped free from the nails!", ZNotifyTone.Good, 3f );
			}

			// Exact weapon_ducttape.lua:201-228 per-bone duct tape struggle (5 tries per 1.0 strip)
			PruneDeadConstraints( _tapeConstraints );
			if ( _tapeConstraints.Count > 0 )
			{
				var c = _tapeConstraints[_tapeConstraints.Count - 1];
				c.Strength = Math.Max( 0f, c.Strength - 0.2f );
				_fakeCooldown = Time.Now + 1.0f;
				BroadcastRagdollSfxRpc( 2, IsFinite( c.HitPos ) ? c.HitPos : GetPelvisPosition(), 0.65f, 1f );
				if ( c.Strength <= 0.001f )
				{
					try { c.Joint?.Remove(); } catch { }
					_tapeConstraints.Remove( c );
				}
				if ( _tapeConstraints.Count > 0 )
				{
					ply.Notify( "I'm taped down! Struggling to tear free...", ZNotifyTone.Warn, 2.5f );
					return false;
				}
				ply.Notify( "Broke free from the duct tape!", ZNotifyTone.Good, 3f );
			}
		}

		var pelvis = GetPelvisPosition();
		if ( !IsFinite( pelvis ) ) pelvis = IsFinite( ply.WorldPosition ) ? ply.WorldPosition : Vector3.Zero;
		var pelVel = GetPelvisVelocity();
		var standPos = FindSafeGetUpPos( pelvis, wideFallback: false, dropFallbackOnFail: false );
		if ( !standPos.HasValue && forced )
			standPos = FindSafeGetUpPos( pelvis, wideFallback: true, dropFallbackOnFail: true );
		if ( !standPos.HasValue && !forced )
		{
			ply.Notify( "Not enough room to stand up.", ZNotifyTone.Neutral, 2f );
			return false;
		}

		ReleaseGrabs();
		RemoveJoint( ref _cuffWeld );
		_cuffActive = false;
		SyncedHandcuffed = false;
		IsTasedActive = false;
		_jumpedFake = false;
		if ( forced )
		{
			RemoveConstraintList( _nailConstraints );
			RemoveConstraintList( _tapeConstraints );
		}

		LastUnfakeTime = Time.Now;
		LastUnfakeHeadRot = GetHeadTransform().Rotation;

		if ( !forced && RagdollObject.IsValid() )
		{
			// Exact sv_tier_0.lua:803-832: keep ragdoll alive for 1.0s during SmoothUnfake 0.8s SLERP!
			DestroyOldRagdoll();
			_oldRagdollObject = RagdollObject;
			_oldRagdollPhysics = RagdollPhysics;
			OldRagdollRenderer = RagdollRenderer;
			OldRagdollObjectId = RagdollObject.Id;
			UnfakeStartTime = Time.Now;

			// Clear any 1P shrunk Head1 / TPIK SetBoneOverride immediately so SmoothUnfake reads uncorrupted bones (#196)
			if ( OldRagdollRenderer.IsValid() )
				OldRagdollRenderer.SceneModel?.ClearBoneOverrides();

			// Exact sv_tier_0.lua:850: detach damage/loot bridge & tags immediately so bullets/melee/traces never hit the transition ragdoll
			var oldBridge = _oldRagdollObject.GetComponent<ZRagdollBridge>();
			if ( oldBridge.IsValid() ) oldBridge.Destroy();
			_oldRagdollObject.Tags.Remove( "fakeragdoll" );
			_oldRagdollObject.Tags.Remove( "ragdoll" );
			_oldRagdollObject.Tags.Add( "effect" );
			_oldRagdollObject.Tags.Add( "noclip" );
			if ( _oldRagdollPhysics.IsValid() )
			{
				foreach ( var part in _oldRagdollPhysics.Bodies )
				{
					if ( !part.Component.IsValid() ) continue;
					part.Component.Tags.Add( "effect" );
					part.Component.Tags.Add( "noclip" );
					if ( part.Component.PhysicsBody is not null )
						part.Component.PhysicsBody.EnableSolidCollisions = false;
				}
			}
			foreach ( var ch in _oldRagdollObject.Children )
				if ( ch.IsValid() && ch.Tags.Has( "clothing" ) ) ch.Enabled = false;
			if ( OldRagdollRenderer.IsValid() )
			{
				OldRagdollRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				if ( OldRagdollRenderer.SceneModel is not null && !ply.HasGModBody )
					OldRagdollRenderer.SceneModel.RenderingEnabled = false;
			}
		}
		else
		{
			DestroyOldRagdoll();
			RemoveJoint( ref _neckJoint );
			UnfakeStartTime = 0f;
			if ( RagdollObject.IsValid() ) RagdollObject.Destroy();
		}

		DestroyCuffProp();
		RagdollObject = null;
		RagdollPhysics = null;
		RagdollRenderer = null;
		RagdollObjectId = Guid.Empty;
		IsFaked = false;
		_hadHeadHidden = false;
		_hadTpikR = false;
		_hadTpikL = false;
		_wasCurledL = false;
		_wasCurledR = false;
		_fakeCooldown = Time.Now + 2.0f; // Exact sv_tier_0.lua:717 CurTime() + 2

		var finalStandPos = standPos ?? (pelvis + Vector3.Up * 8f);
		var clampedVel = IsFinite( pelVel ) ? ClampLen( pelVel, 220f ) : Vector3.Zero;
		ply.WorldPosition = finalStandPos;
		// Start crouched (exact sv_tier_0.lua:740 +duck) BEFORE re-enabling collider so 36u clearance trace matches collider height!
		if ( ply.Controller.IsValid() )
		{
			ply.Controller.UpdateDucking( true );
			ply.IsCrouching = true;
		}
		ply.SetStandingVisible( true );
		if ( ply.Controller.IsValid() && ply.Controller.Body.IsValid() )
			ply.Controller.Body.Velocity = clampedVel;
		if ( !ply.IsBot )
			ply.ApplyOwnerFakeExitRpc( finalStandPos, clampedVel );
		if ( _savedFlashlight && ply.Inventory?.HasFlashlight == true )
			ply.FlashlightOn = true;
		_savedFlashlight = false;
		return true;
	}

	private Vector3? FindSafeGetUpPos( Vector3 center, bool wideFallback = false, bool dropFallbackOnFail = false )
	{
		if ( !IsFinite( center ) ) return null;
		var hull = new BBox( new Vector3( -10f, -10f, 0f ), new Vector3( 10f, 10f, 36f ) );
		Vector3? best = null;
		float bestDist2 = float.MaxValue;
		float xyRange = wideFallback ? 64f : 32f;
		float zMin = wideFallback ? -12f : -8f;
		float zMax = wideFallback ? 48f : 32f;
		int samples = wideFallback ? 64 : 54;

		for ( int i = 0; i < samples; i++ )
		{
			Vector3 offset = i switch
			{
				0 => Vector3.Zero,
				1 => Vector3.Up * 6f,
				2 => Vector3.Up * 16f,
				3 => Vector3.Up * 26f,
				_ => new Vector3( Game.Random.Float( -xyRange, xyRange ), Game.Random.Float( -xyRange, xyRange ), Game.Random.Float( zMin, zMax ) )
			};
			var candidate = center + offset;
			if ( i > 0 )
			{
				var los = Scene.Trace.Ray( center + Vector3.Up * 4f, candidate )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run();
				if ( los.Hit ) continue;
			}
			var check = Scene.Trace.Box( hull, candidate, candidate )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run();
			if ( check.Hit || check.StartedSolid ) continue;
			var drop = Scene.Trace.Box( hull, candidate, candidate + Vector3.Down * 128f )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run();
			if ( drop.StartedSolid ) continue;
			var finalPos = drop.Hit ? drop.EndPosition + Vector3.Up * 1.0f : candidate;
			if ( drop.Hit )
			{
				var verify = Scene.Trace.Box( hull, finalPos, finalPos )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run();
				if ( verify.Hit || verify.StartedSolid ) continue;
			}
			float d2 = finalPos.DistanceSquared( center );
			if ( d2 < bestDist2 )
			{
				bestDist2 = d2;
				best = finalPos;
				if ( i <= 3 ) break;
			}
		}
		if ( !best.HasValue && dropFallbackOnFail )
		{
			var fbDrop = Scene.Trace.Box( hull, center + Vector3.Up * 4f, center + Vector3.Down * 128f )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run();
			return fbDrop.Hit ? fbDrop.EndPosition + Vector3.Up * 1.0f : center;
		}
		return best;
	}

	private void Server_OnFixedUpdate()
	{
		float dt = Math.Clamp( Time.Delta, 0.004f, 0.05f );
		float now = Time.Now;
		var ply = Player;

		// Keep remote OldRagdollRenderer resolved even before PreRender
		if ( !Networking.IsHost ) ResolveRemoteOldRagdoll();

		// Tick 1.0s lingering FakeUp ragdoll (Block 1 shadow-pull toward standing pose + cleanup)
		if ( Networking.IsHost && _oldRagdollObject.IsValid() )
		{
			if ( UnfakeStartTime <= 0f || now >= UnfakeStartTime + 1.0f || !ply.IsValid() || IsFaked )
			{
				DestroyOldRagdoll();
			}
			else if ( _oldRagdollPhysics.IsValid() )
			{
				GuardCrazyPhysics( _oldRagdollPhysics );
				TickActiveStandUpBlend( _oldRagdollPhysics, ply, dt, isRagdollCombat: false );
			}
		}

		if ( !IsFaked )
		{
			if ( Networking.IsHost && ply.IsValid() && IsFinite( ply.WorldPosition ) )
			{
				// Track live standing velocity (including position-derivative fallback for remote clients) so EnterFake
				// always transfers 100% authentic sprint/strafe/jump/fall inertia into the ragdoll.
				Vector3 posVel = Vector3.Zero;
				if ( _lastStandingTime > 0f )
				{
					float span = now - _lastStandingTime;
					var delta = ply.WorldPosition - _lastStandingPos;
					if ( span >= 0.004f && span <= 0.15f && delta.LengthSquared <= 90f * 90f )
						posVel = ClampLen( delta / span, 2500f );
				}
				_lastStandingPos = ply.WorldPosition;
				_lastStandingTime = now;
				if ( ply.Controller.IsValid() && IsFinite( ply.Controller.Velocity ) && ply.Controller.Velocity.LengthSquared > 1f )
					_trackedStandingVel = ply.Controller.Velocity;
				else if ( ply.Controller.IsValid() && ply.Controller.Body.IsValid() && IsFinite( ply.Controller.Body.Velocity ) && ply.Controller.Body.Velocity.LengthSquared > 1f )
					_trackedStandingVel = ply.Controller.Body.Velocity;
				else
					_trackedStandingVel = posVel;
			}
			if ( !Networking.IsHost && (RagdollObject is not null || RagdollRenderer is not null) )
			{
				DestroyCuffProp();
				StopTaserLoop();
				RagdollObject = null;
				RagdollRenderer = null;
				RagdollPhysics = null;
				_hadHeadHidden = false;
				_hadTpikR = false;
				_hadTpikL = false;
				_wasCurledL = false;
				_wasCurledR = false;
			}
			return;
		}

		if ( !Networking.IsHost )
		{
			ResolveRemoteRagdoll();
			return;
		}

		if ( !ply.IsValid() || !RagdollPhysics.IsValid() )
		{
			ForceDestroyRagdoll();
			return;
		}

		var org = ply.Organism;
		if ( !org.IsValid() || !org.Alive ) return;

		// One-shot Tick-1 guard: if ModelPhysics/Rigidbody startup wiped Frame-0 velocities or ideal masses
		// before the first Rubikon step, restore exact ValveBiped masses & standing inertia cleanly.
		if ( IsValveRagdoll )
		{
			var sMassCheck = GetBonePhysicsBody( "spine_2" );
			if ( sMassCheck is not null && (sMassCheck.Mass > 27.5f || sMassCheck.Mass < 20.5f) )
				ApplyIdealValveRagdollMasses( RagdollPhysics );
		}
		if ( _pendingInitVelCheck )
		{
			_pendingInitVelCheck = false;
			var pCheck = GetBonePhysicsBody( "pelvis" ) ?? GetBonePhysicsBody( "spine_2" );
			if ( pCheck is not null && pCheck.Velocity.LengthSquared < _pendingInitVel.LengthSquared * 0.25f )
			{
				float totM = 0f;
				foreach ( var part in RagdollPhysics.Bodies )
				{
					var b = part.Component.IsValid() ? part.Component.PhysicsBody : null;
					if ( b is not null && float.IsFinite( b.Mass ) && b.Mass > 0.001f ) totM += b.Mass;
				}
				if ( totM < 1f ) totM = MathF.Max( RagdollPhysics.Mass, 1f );
				foreach ( var part in RagdollPhysics.Bodies )
				{
					if ( !part.Component.IsValid() ) continue;
					var b = part.Component.PhysicsBody;
					if ( b is null ) { part.Component.Velocity = _pendingInitVel; continue; }
					b.Velocity = _pendingInitVel;
					part.Component.Velocity = _pendingInitVel;
					b.Sleeping = false;
					if ( _pendingInitExtraImpulse.HasValue && IsFinite( _pendingInitExtraImpulse.Value ) )
						b.ApplyImpulse( ClampLen( _pendingInitExtraImpulse.Value * (b.Mass / totM), 4000f ) );
				}
			}
			_pendingInitExtraImpulse = null;
		}

		// Crazy-physics guard (sh_physhandler.lua:57-106): release hand welds if any bone was snapped so welds never slingshot!
		if ( GuardCrazyPhysics( RagdollPhysics ) && (IsGrabbingLeft || IsGrabbingRight) )
			ReleaseGrabs();
		if ( _queuedForces.Count > 0 ) DrainQueuedForces();

		var pelvis = GetBonePhysicsBody( "pelvis" );
		var spine = GetBonePhysicsBody( "spine_2" ) ?? pelvis;
		var head = GetBonePhysicsBody( "head" );

		// RagdollCombat allows freemove walking while active (sv_control.lua:194-256); otherwise anchor player to Head1 (sv_control.lua:240, 253)
		bool ragdollCombatActive = ZConVars.RagdollCombat && !org.IsStunned && !org.Otrub
			&& org.LightStunUntil < now && org.Spine1 < 1f && org.CanMove && org.TaseredUntil <= now;
		if ( !ragdollCombatActive )
		{
			var anchorPos = (head is not null && IsFinite( head.Position )) ? head.Position
				: (pelvis is not null && IsFinite( pelvis.Position ) ? pelvis.Position : ply.WorldPosition);
			if ( IsFinite( anchorPos ) ) ply.WorldPosition = anchorPos;
		}
		if ( ply.Controller.IsValid() )
		{
			if ( ply.Controller.ColliderObject.IsValid() )
				ply.Controller.ColliderObject.Enabled = ragdollCombatActive;
			if ( ply.Controller.Body.IsValid() )
			{
				ply.Controller.Body.MotionEnabled = ragdollCombatActive;
				if ( !ragdollCombatActive ) ply.Controller.Body.Velocity = Vector3.Zero;
			}
			ply.Controller.UseInputControls = ragdollCombatActive && !ply.IsBot;
		}

		// Dynamic collision toggle (sv_organism.lua:541-542): >200 HU/s solid against players, <=200 passable
		if ( now >= _nextCollisionCheck && spine is not null && RagdollObject.IsValid() )
		{
			_nextCollisionCheck = now + 0.1f;
			bool fast = spine.Velocity.LengthSquared > 200f * 200f;
			if ( fast != _isFastCollision )
			{
				_isFastCollision = fast;
				SetRagdollCollisionTags( fast );
			}
		}

		// Power update every 0.1s (sv_control.lua:183-185)
		if ( now >= _nextPowerUpdate )
		{
			_nextPowerUpdate = now + 0.1f;
			float baseP = (org.Pain > 50f || org.Blood < 2900f || org.O2 < 5f) ? 0.3f
				: (org.Pain > 20f || org.Blood < 4200f || org.O2 < 10f) ? 0.5f : 1f;
			Power = Math.Clamp( baseP * org.Consciousness, 0f, 1f );
		}

		// Sync handcuff weld state
		EnsureHandcuffWeld( org );

		// Taser convulsions (weapon_taser.lua:254-315): synced looping tazer.wav + 1/6250 heartstop @ 50Hz
		bool tasedNow = org.TaseredUntil > now && spine is not null;
		if ( IsTasedActive != tasedNow ) IsTasedActive = tasedNow;
		if ( tasedNow )
		{
			if ( IsGrabbingLeft || IsGrabbingRight ) ReleaseGrabs();
			if ( org.HoldingBreath ) org.HoldingBreath = false;
			var targetRot = RotateAroundWorld( (spine.Rotation.Angles() + ZMath.AngleRand( -5f, 5f )).ToRotation(), spine.Rotation.Up, 180f );
			float mul = 1000f * Math.Clamp( org.Pulse / 70f, 0.2f, 1.5f );
			foreach ( var tb in TaserBones )
				ApplyShadowControl( GetBonePhysicsBody( tb ), null, targetRot, 0.001f, mul, 50f, 0f, 0f, 0.9f, 1f, dt );
			org.AvgPain = Math.Min( org.AvgPain + dt * 2f, 150f );
			if ( Game.Random.Int( 1, 6250 ) == 1 ) org.HeartStop = !org.HeartStop;
			TickImpactDamageAndFoley( org, spine, head, pelvis, now );
			UpdateSyncedTransforms();
			return;
		}

		// Brain-injury fencing spasms (sv_brainfuck.lua:40-51, 121-171, 231): exact fencing duration fade
		if ( org.FencingUntil > now && spine is not null )
		{
			if ( MathF.Abs( org.FencingUntil - _fencingTrackedUntil ) > 0.05f )
			{
				_fencingTrackedUntil = org.FencingUntil;
				_fencingDuration = MathF.Max( org.FencingUntil - now, 0.5f );
			}
			if ( now >= _nextFencingTick )
			{
				_nextFencingTick = now + 0.1f;
				float fade = Math.Clamp( (org.FencingUntil - now) / MathF.Max( _fencingDuration, 0.5f ), 0.1f, 1f );
				float pulse = 0.85f + 0.15f * MathF.Sin( 4f * now );
				if ( org.Spine2 < 1f && org.Spine3 < 0.5f )
				{
					var lUpper = GetBonePhysicsBody( "arm_upper_L" );
					var rUpper = GetBonePhysicsBody( "arm_upper_R" );
					if ( lUpper is not null ) ApplyTowardImpulse( "hand_L", lUpper.MassCenter, 350f * fade * pulse * 1.0f, 15f * fade );
					if ( rUpper is not null ) ApplyTowardImpulse( "hand_R", rUpper.MassCenter, 350f * fade * pulse * 1.0f, 15f * fade );
					ApplyTowardImpulse( "arm_lower_L", spine.MassCenter, 350f * fade * pulse * 0.8f, 15f * fade );
					ApplyTowardImpulse( "arm_lower_R", spine.MassCenter, 350f * fade * pulse * 0.8f, 15f * fade );
					ApplyTowardImpulse( "arm_upper_L", spine.MassCenter, 350f * fade * pulse * 0.5f, 15f * fade );
					ApplyTowardImpulse( "arm_upper_R", spine.MassCenter, 350f * fade * pulse * 0.5f, 15f * fade );

					var rThigh = GetBonePhysicsBody( "leg_upper_R" );
					if ( org.Spine1 < 1f && rThigh is not null )
					{
						ApplyTowardImpulse( "leg_lower_R", rThigh.MassCenter, 350f * fade * pulse * 0.4f, 10f * fade );
						ApplyTowardImpulse( "ValveBiped.Bip01_R_Foot", rThigh.MassCenter, 350f * fade * pulse * 0.6f, 10f * fade );
					}
				}
			}
		}

		// Decerebrate posturing (sv_organism.lua:473-488): extend both hands & feet along -spine.Forward * 500
		if ( (org.Posturing || IsPosturing) && spine is not null && IsFinite( spine.Rotation ) && org.Spine2 < 1f && org.Spine3 < 0.5f )
		{
			var extForce = ClampLen( -spine.Rotation.Forward * (500f * VPhysImpulseScale * dt * 20f), 900f );
			if ( IsFinite( extForce ) )
			{
				void PushPosture( string bn )
				{
					var pb = GetBonePhysicsBody( bn );
					if ( pb is not null ) { pb.Sleeping = false; pb.ApplyImpulse( extForce ); }
				}
				PushPosture( "hand_L" );
				PushPosture( "hand_R" );
				if ( org.Spine1 < 1f )
				{
					PushPosture( "ValveBiped.Bip01_L_Foot" );
					PushPosture( "ValveBiped.Bip01_R_Foot" );
				}
			}
		}

		// Note: rigor mortis tremor is intentionally ONLY on ZCorpse (RagdollDeath) — living unconscious ragdolls stay limp!

		// CanControlFake gate (sv_control.lua:163-167): stun/otrub blocks all conscious control
		if ( !org.IsStunned && org.CanMoveHead && !org.Otrub )
		{
			TickConsciousControl( ply, org, pelvis, spine, head, dt, now );
		}
		else
		{
			if ( IsGrabbingLeft || IsGrabbingRight ) ReleaseGrabs();
			if ( org.HoldingBreath ) org.HoldingBreath = false;
		}

		// Fallback multi-bone impact trace (complements real ICollisionListener relay)
		TickImpactDamageAndFoley( org, spine, head, pelvis, now );

		UpdateSyncedTransforms();
	}

	private bool IsBodyInWater( PhysicsBody body )
	{
		if ( body is null || !Scene.IsValid() || !IsFinite( body.MassCenter ) ) return false;
		return Scene.Trace.Sphere( 4f, body.MassCenter, body.MassCenter ).WithTag( "water" ).HitTriggersOnly().Run().Hit;
	}

	// When looking over the top on the floor, keep the gaze direction but mirror
	// the inverted bank. Driving the head below the pelvis jams the neck against the floor.
	private static Rotation GroundedFacing( Rotation view )
	{
		if ( view.Up.z >= 0f ) return view;
		var projectedUp = Vector3.Up - view.Forward * view.Forward.z;
		if ( projectedUp.LengthSquared < 0.0001f ) return view;
		var up = view.Up - projectedUp * (2f * view.Up.z / projectedUp.LengthSquared);
		return Rotation.LookAt( view.Forward, up );
	}

	// Turning only the spine can stall against the hips and planted legs. Apply a
	// bounded yaw impulse around the combined mass center so the feet follow the turn.
	private void AssistGroundTurn( Rotation error, float power, float dt )
	{
		if ( !IsFinite( error ) || power <= 0f || dt <= 0f ) return;
		// Isolate the twist around world up so leaning through a pole doesn't
		// weaken the turn. The shared target limits the error to 90 degrees.
		float twistLength = MathF.Sqrt( error.w * error.w + error.z * error.z );
		float turn = (error.w < 0f ? -2f : 2f) * error.z / MathF.Max( 0.5f, twistLength );
		if ( MathF.Abs( turn ) < 0.05f ) return;

		var bodies = RagdollPhysics.Bodies;
		float mass = 0f;
		Vector3 center = Vector3.Zero, velocity = Vector3.Zero;
		foreach ( var part in bodies )
		{
			var body = part.Component.IsValid() ? part.Component.PhysicsBody : null;
			if ( body is null || !body.MotionEnabled || !float.IsFinite( body.Mass ) || body.Mass <= 0f
				|| !IsFinite( body.MassCenter ) || !IsFinite( body.Velocity ) ) return;
			mass += body.Mass;
			center += body.MassCenter * body.Mass;
			velocity += body.Velocity * body.Mass;
		}
		if ( mass <= 0f ) return;
		center /= mass;
		velocity /= mass;
		float speed = Math.Clamp( turn * 16f, -9f, 9f ) * power;
		Vector3 TurnVelocityDelta( PhysicsBody body )
		{
			var tangent = Vector3.Cross( Vector3.Up, body.MassCenter - center );
			return tangent * speed - (body.Velocity - velocity).WithZ( 0f );
		}

		// Limit the fastest limb and use the same gain for all parts. The impulses
		// then sum to zero, preserving translation and leaving vertical motion alone.
		float peakSq = 0f;
		foreach ( var part in bodies )
			peakSq = MathF.Max( peakSq, TurnVelocityDelta( part.Component.PhysicsBody ).LengthSquared );
		if ( !float.IsFinite( peakSq ) || peakSq < 0.01f ) return;

		float gain = MathF.Min( 25f * dt, 2350f * dt * power / MathF.Sqrt( peakSq ) );
		foreach ( var part in bodies )
		{
			var body = part.Component.PhysicsBody;
			body.Sleeping = false;
			body.ApplyImpulse( TurnVelocityDelta( body ) * (gain * body.Mass) );
		}
	}

	private void TickConsciousControl( ZPlayer ply, ZOrganism org, PhysicsBody pelvis, PhysicsBody spine, PhysicsBody head, float dt, float now )
	{
		float pwr = Math.Clamp( Power, 0f, 1f );
		var activeDef = ply.Inventory?.ActiveDef;
		bool holdingGun = activeDef?.IsFirearm == true;
		bool holdingMelee = activeDef?.Category == ZWeaponCategory.Melee;
		bool isPistol = activeDef?.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;
		bool hasRagdollFunc = activeDef is { Category: ZWeaponCategory.Medicine } || activeDef?.Id == "weapon_walkie_talkie";

		var eyeAng = ply.IsLocalHuman ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
		var eyeRot = ply.IsLocalHuman ? ply.LocalEyeRotation : eyeAng.ToRotation();
		var angles2Rot = RotateAroundWorld( eyeRot, eyeRot.Right, 30f ); // pitched 30 deg up (sv_control.lua:317)
		var rootVel = pelvis?.Velocity ?? Vector3.Zero;
		float vellen = rootVel.Length;
		var move = ply.NetInputMove;

		bool inMove = false;
		// Block 1: Active RagdollCombat with exact 10u ground check, jump impulse, and HitBones 2s limpness (sv_control.lua:177-246)
		bool jumpDown = ply.NetInputJump || RagdollCombatJumpInput || (ply.IsLocalHuman && !ZPlayer.AnyMenuOpen && Input.Down( "Jump" ));
		if ( !jumpDown ) _jumpedFake = false;

		if ( ZConVars.RagdollCombat && org.LightStunUntil < now && org.Spine1 < 1f && org.CanMove )
		{
			bool rcGrounded = Scene.Trace.Ray( ply.WorldPosition + Vector3.Up * 2f, ply.WorldPosition + Vector3.Down * 10f )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.IgnoreGameObjectHierarchy( RagdollObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "noclip" ).Run().Hit;

			if ( rcGrounded && !_jumpedFake )
			{
				if ( jumpDown )
				{
					if ( IsGrabbingLeft || IsGrabbingRight ) ReleaseGrabs();
					_jumpedFake = true;
					// Match sv_stamina.lua:135 FinishMove jump stamina cost (JumpPower / 10 = 18)
					if ( ZConVars.FakeStamina && !ZConVars.InfStamina )
						org.Stamina = MathF.Max( org.Stamina - 18f, 0f );
					foreach ( var part in RagdollPhysics.Bodies )
					{
						var pb = part.Component.IsValid() ? part.Component.PhysicsBody : null;
						if ( pb is null || !float.IsFinite( pb.Mass ) || pb.Mass <= 0.1f ) continue;
						pb.Sleeping = false;
						// Mass-proportioned upward impulse matching Lua sv_control.lua:228 (15000 VPhysics jump without tearing light joints)
						pb.ApplyImpulse( ClampLen( Vector3.Up * (260f * pb.Mass), 4000f ) );
					}
				}
				else
				{
					inMove = true;
					TickActiveStandUpBlend( RagdollPhysics, ply, dt, isRagdollCombat: true );
				}
			}
		}

		// Block 2: Exact GitHub Spine2 <-> Head1 coupling (sv_control.lua:277-310) + grounded back support on E
		// Both Spine2 (phys 1) and Head1 (phys 10) activate strictly together inside wantAlign, with Head1 snappier
		// and tighter-damped than Spine2 (100/60 vs 80/20 in Lua) so Head leads Spine smoothly without neck whip.
		bool gunUseActive = holdingGun && (ply.IsAiming || ply.NetInputAttack2 || ply.NetInputUse || ply.IsRestingBipod);
		bool wantAlign = ply.NetInputUse
			|| gunUseActive
			|| (holdingMelee && (ply.NetInputAttack1 || ply.NetInputAttack2))
			|| ZConVars.RagdollCombat;
		bool grabbingAny = IsGrabbingLeft || IsGrabbingRight;
		bool grabbingAnyWorld = (IsGrabbingLeft && _leftGrabIsWorld) || (IsGrabbingRight && _rightGrabIsWorld);
		bool grabbingAnyWall = (IsGrabbingLeft && _leftGrabIsWorld && MathF.Abs( _leftGrabNormal.z ) < 0.65f)
			|| (IsGrabbingRight && _rightGrabIsWorld && MathF.Abs( _rightGrabNormal.z ) < 0.65f);
		// Suppress A/D corkscrew roll while grabbing a wall/prop (unless on fire) so anchored wrists never whip the torso!
		bool rollingFloor = !inMove && MathF.Abs( move.y ) > 0.1f && (org.IsOnFire || (!wantAlign && !grabbingAny));
		var ragModel = RagdollPhysics?.Model ?? RagdollRenderer?.Model;
		bool onGround = spine is not null && Scene.Trace.Ray( spine.MassCenter, spine.MassCenter + Vector3.Down * 58f )
			.IgnoreGameObjectHierarchy( RagdollObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "weapon", "noclip", "sky" ).Run().Hit;

		if ( wantAlign )
		{
			bool freeOnFloor = onGround && !inMove && !grabbingAny && !ply.NetInputDuck
				&& !org.Handcuffed && !HasNails && !HasDuctTape && org.Spine1 < 1f && vellen < 260f;
			var bodyFacing = freeOnFloor ? GroundedFacing( eyeRot ) : eyeRot;
			if ( org.CanMove && !rollingFloor && spine is not null )
			{
				var spineFacing = bodyFacing;
				// Leave some travel inside the ValveBiped neck's +/-20 degree twist limit.
				if ( holdingGun && !isPistol )
				{
					float shoulderYaw = -18f * Math.Clamp( bodyFacing.Up.z * 2f, 0f, 1f );
					spineFacing = RotateAroundWorld( spineFacing, spineFacing.Up, shoulderYaw );
				}
				// Exact sv_control.lua:288-290: IN_DUCK pitches Spine2 +30 deg back/up to make room for tucked knees/kicks
				if ( ply.NetInputDuck )
					spineFacing = RotateAroundWorld( spineFacing, spineFacing.Right, 30f );
				if ( holdingGun && ply.IsRestingBipod )
					spineFacing = RotateAroundWorld( spineFacing, spineFacing.Right, -Math.Clamp( 50f - eyeAng.pitch, -30f, 55f ) );
				var targetSpineRot = ComputeBoneWorldTargetRotation( ragModel, IsValveRagdoll ? "ValveBiped.Bip01_Spine2" : "spine_2", spineFacing, isSpineFallback: true );
				if ( freeOnFloor && pelvis is not null && spine != pelvis )
				{
					// Near a half-turn, the joints can pick opposite shortest paths. Give
					// them one intermediate pose that advances with the actual torso.
					var remaining = (spine.Rotation * targetSpineRot.Inverse).Normal;
					float degrees = remaining.Angle();
					if ( degrees > 90f )
					{
						var offset = Rotation.Slerp( remaining, Rotation.Identity, 90f / degrees );
						targetSpineRot = (offset * targetSpineRot).Normal;
						spineFacing = (offset * spineFacing).Normal;
						bodyFacing = (offset * bodyFacing).Normal;
					}
					AssistGroundTurn( (targetSpineRot * spine.Rotation.Inverse).Normal, pwr, dt );
				}

				// Spine2 slightly softer than Head1 (GitHub 80/20 vs Head 100/60) so heavy 24kg torso never whips 5kg head!
				float spineAngSpd = grabbingAnyWall ? 165f : (freeOnFloor ? 400f : 340f);
				float spineT = grabbingAnyWall ? 0.085f : 0.055f;

				// Grounded Newton's-3rd-Law upright back support on E / aiming (disabled while holding CTRL so hips curl & kick freely!)
				Vector3? spineSupportPos = null;
				PhysicsBody spineCounter = null;
				float spineLinSpd = 0f;
				float spineLinDamp = 0f;
				if ( onGround && !ply.NetInputDuck && !grabbingAnyWall && spineFacing.Up.z > 0.1f && pelvis is not null && IsFinite( pelvis.MassCenter ) && org.Spine1 < 1f )
				{
					Vector3 rawUp = Vector3.Lerp( Vector3.Up, spineFacing.Up, 0.55f );
					if ( rawUp.z < 0.35f ) rawUp = rawUp.WithZ( 0.45f );
					Vector3 uprightAxis = rawUp.LengthSquared > 1e-4f ? rawUp.Normal : Vector3.Up;
					spineSupportPos = pelvis.MassCenter + uprightAxis * 12.2f;
					spineCounter = pelvis;
					spineLinSpd = 175f;
					spineLinDamp = 75f;
				}
				ApplyShadowControl( spine, spineSupportPos, targetSpineRot, spineT, spineAngSpd, 110f, spineLinSpd, spineLinDamp, 0.90f, pwr, dt, spineCounter );

				// Gentle pelvis follow when NOT ducking: blends toward spineFacing (not rigid vertical-only) so Pelvis->Spine2 50-deg joint never jams
				if ( onGround && !ply.NetInputDuck && !grabbingAnyWall && spineFacing.Up.z > 0.1f && pelvis is not null && org.Spine1 < 1f )
				{
					var pelvisFacing = Rotation.Slerp( Rotation.FromYaw( spineFacing.Yaw() ), spineFacing, 0.45f );
					var targetPelvisRot = ComputeBoneWorldTargetRotation( ragModel, IsValveRagdoll ? "ValveBiped.Bip01_Pelvis" : "pelvis", pelvisFacing, isSpineFallback: true );
					ApplyShadowControl( pelvis, null, targetPelvisRot, 0.085f, freeOnFloor ? 220f : 150f, 70f, 0f, 0f, 0.86f, pwr, dt );
				}
			}

			if ( org.CanMoveHead && head is not null )
			{
				var headFacing = bodyFacing;
				// Exact sv_control.lua:303-305: IN_DUCK tucks chin forward/down (softer while aiming a gun so sights stay usable)
				if ( ply.NetInputDuck )
					headFacing = RotateAroundWorld( headFacing, headFacing.Right, holdingGun ? -25f : -70f );
				var targetHeadRot = ComputeBoneWorldTargetRotation( ragModel, IsValveRagdoll ? "ValveBiped.Bip01_Head1" : "head", headFacing, isSpineFallback: false );
				// Head1 snappier & tighter-damped than Spine2 (GitHub 100/60 vs Spine 80/20) so Head leads Spine cleanly!
				ApplyShadowControl( head, null, targetHeadRot, 0.040f, freeOnFloor ? 480f : 420f, 160f, 0f, 0f, 0.94f, pwr, dt );
			}
		}

		if ( org.Handcuffed || !org.CanMove )
		{
			if ( IsGrabbingLeft || IsGrabbingRight ) ReleaseGrabs();
			return;
		}

		var lhand = GetBonePhysicsBody( "hand_L" );
		var rhand = GetBonePhysicsBody( "hand_R" );
		var lUpper = GetBonePhysicsBody( "arm_upper_L" );
		var rUpper = GetBonePhysicsBody( "arm_upper_R" );
		var lLower = GetBonePhysicsBody( "arm_lower_L" );
		var rLower = GetBonePhysicsBody( "arm_lower_R" );

		// Helper: clamp arm reach targets strictly outside solid walls/floors so hands never push into concrete
		Vector3 ClampReachOutsideWalls( Vector3 shoulderPos, Vector3 rawTarget )
		{
			if ( !Scene.IsValid() || !IsFinite( shoulderPos ) || !IsFinite( rawTarget ) ) return rawTarget;
			var tr = Scene.Trace.Sphere( 2.2f, shoulderPos, rawTarget )
				.IgnoreGameObjectHierarchy( RagdollObject )
				.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup", "weapon", "noclip" ).Run();
			if ( tr.Hit && !tr.StartedSolid && IsFinite( tr.EndPosition ) )
				return tr.EndPosition + tr.Normal * 0.4f;
			return rawTarget;
		}

		// Run Hand Grabbing & Choking BEFORE Blocks 3/4/5 so a newly welded hand is NEVER simultaneously driven by reach!
		if ( !hasRagdollFunc )
		{
			if ( org.Stamina < 2f ) _handsStunUntil = now + 2f;
			bool canGrab = now >= _handsStunUntil;

			// Choking detection when holding BOTH Shift and Alt (sv_control.lua:530-561)
			ZFakeRagdoll chokeCand = null;
			PhysicsBody chokeHead = null;
			if ( canGrab && ply.NetInputRun && ply.NetInputWalk && lhand is not null && rhand is not null )
			{
				var cStart = lhand.MassCenter + lhand.Rotation.Forward * 5f;
				var cEnd = rhand.MassCenter + lhand.Rotation.Forward * 5f;
				var ctr = Scene.Trace.Ray( cStart, cEnd ).IgnoreGameObjectHierarchy( RagdollObject )
					.WithTag( "fakeragdoll" ).Run();
				if ( ctr.Hit )
				{
					var br = ctr.GameObject?.GetComponentInParent<ZRagdollBridge>();
					if ( br.IsValid() && br.OwnerPlayer.IsValid() && br.OwnerPlayer != ply && br.OwnerPlayer.Fake.IsValid() )
					{
						var vHead = br.OwnerPlayer.Fake.GetBonePhysicsBody( "head" );
						if ( vHead is not null && (ctr.Body == vHead || ctr.HitPosition.Distance( vHead.MassCenter ) < 12f) )
						{
							chokeCand = br.OwnerPlayer.Fake;
							chokeHead = vHead;
							if ( _leftChokeTarget != chokeCand ) { BreakHandGrab( true ); _leftGrabCd = 0f; }
							if ( _rightChokeTarget != chokeCand ) { BreakHandGrab( false ); _rightGrabCd = 0f; }
						}
					}
				}
			}

			// Exact sv_control.lua:587-589 (#210): block left-hand grab during shell-by-shell reloads too!
			bool reloading = (ply.Weapons?.IsReloading ?? false) || (ply.Weapons?.ShootgunReloadUntil ?? 0f) > now;
			UpdateHandGrab( true, canGrab && ply.NetInputRun && !org.LArmAmputated && !reloading, ply, eyeRot, chokeCand, chokeHead, dt, now );
			UpdateHandGrab( false, canGrab && ply.NetInputWalk && !org.RArmAmputated && !holdingGun && !holdingMelee, ply, eyeRot, chokeCand, chokeHead, dt, now );

			// Refresh grab flags after UpdateHandGrab so Blocks 3–10 see Frame-0 weld state immediately
			grabbingAny = IsGrabbingLeft || IsGrabbingRight;
			grabbingAnyWorld = (IsGrabbingLeft && _leftGrabIsWorld) || (IsGrabbingRight && _rightGrabIsWorld);
			grabbingAnyWall = (IsGrabbingLeft && _leftGrabIsWorld && MathF.Abs( _leftGrabNormal.z ) < 0.65f)
				|| (IsGrabbingRight && _rightGrabIsWorld && MathF.Abs( _rightGrabNormal.z ) < 0.65f);
			if ( grabbingAny && !org.IsOnFire ) rollingFloor = false;
		}
		else
		{
			// Release existing grabs cleanly when switching to Medicine/Walkie-Talkie so hands never stay stuck welded (#187)
			if ( IsGrabbingLeft || IsGrabbingRight ) ReleaseGrabs();
			grabbingAny = grabbingAnyWorld = grabbingAnyWall = false;
		}

		// Block 3: Wound-clutching & fetal curl on drop (sv_control.lua:324-382)
		// All internal limb pulls apply Newton's 3rd Law counter-impulse to spine/pelvis so clutching never drags the body.
		if ( org.Wounds.Count > 0 && now < _enteredAt + 2.5f && spine is not null )
		{
			bool nearGround = Scene.Trace.Ray( spine.MassCenter, spine.MassCenter + Vector3.Down * 60f )
				.IgnoreGameObjectHierarchy( RagdollObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "weapon", "noclip", "sky" ).Run().Hit;
			if ( nearGround )
			{
				// Pick the worst/largest wound regardless of list sort order (sv_control.lua:333, 357)
				var w = org.Wounds[^1];
				for ( int wi = 0; wi < org.Wounds.Count; wi++ )
					if ( org.Wounds[wi].Size > w.Size ) w = org.Wounds[wi];
				var wPb = GetBonePhysicsBody( w.BoneName ) ?? spine;
				var wPos = wPb.Position + wPb.Rotation * w.LocalOffset;
				bool wLeftArm = w.BoneName?.Contains( "L_Hand", StringComparison.OrdinalIgnoreCase ) == true
					|| w.BoneName?.Contains( "L_Forearm", StringComparison.OrdinalIgnoreCase ) == true
					|| w.BoneName?.Contains( "L_UpperArm", StringComparison.OrdinalIgnoreCase ) == true;
				bool wRightArm = w.BoneName?.Contains( "R_Hand", StringComparison.OrdinalIgnoreCase ) == true
					|| w.BoneName?.Contains( "R_Forearm", StringComparison.OrdinalIgnoreCase ) == true
					|| w.BoneName?.Contains( "R_UpperArm", StringComparison.OrdinalIgnoreCase ) == true;
				var chestFront = spine.MassCenter - spine.Rotation.Right * 12f;

				if ( !ply.NetInputAttack1 && !IsGrabbingLeft && !wLeftArm && !org.LArmAmputated )
				{
					ApplyShadowControl( lUpper, chestFront, null, 0.06f, 0f, 0f, 65f, 30f, 0.9f, pwr, dt, spine, pelvis );
					if ( lhand is not null )
						ApplyShadowControl( lhand, wPos - (wPos - lhand.MassCenter).Normal * 2f, null, 0.05f, 0f, 0f, 120f, 40f, 0.9f, pwr, dt, spine, pelvis );
				}
				if ( !ply.NetInputAttack2 && !IsGrabbingRight && !wRightArm && !org.RArmAmputated )
				{
					ApplyShadowControl( rUpper, chestFront, null, 0.06f, 0f, 0f, 65f, 30f, 0.9f, pwr, dt, spine, pelvis );
					if ( rhand is not null )
						ApplyShadowControl( rhand, wPos - (wPos - rhand.MassCenter).Normal * 2f, null, 0.05f, 0f, 0f, 120f, 40f, 0.9f, pwr, dt, spine, pelvis );
				}
				if ( !ply.NetInputUse && now > _enteredAt + 1.1f )
				{
					var rThigh = GetBonePhysicsBody( "leg_upper_R" );
					if ( rThigh is not null )
					{
						ApplyShadowControl( spine, rThigh.MassCenter, null, 0.08f, 0f, 0f, 45f, 25f, 0.9f, pwr, dt, rThigh );
						if ( !IsGrabbingRight ) ApplyShadowControl( rUpper, rThigh.MassCenter, null, 0.08f, 0f, 0f, 45f, 20f, 0.9f, pwr, dt, spine, pelvis );
						if ( !IsGrabbingLeft ) ApplyShadowControl( lUpper, rThigh.MassCenter, null, 0.08f, 0f, 0f, 45f, 20f, 0.9f, pwr, dt, spine, pelvis );
					}
					var fwdSpine = spine.MassCenter + spine.Rotation.Forward * 14f;
					ApplyShadowControl( GetBonePhysicsBody( "leg_upper_L" ), fwdSpine, null, 0.08f, 0f, 0f, 45f, 20f, 0.9f, pwr, dt, spine );
					ApplyShadowControl( GetBonePhysicsBody( "leg_upper_R" ), fwdSpine, null, 0.08f, 0f, 0f, 45f, 20f, 0.9f, pwr, dt, spine );
				}
			}
		}

		// Block 4, 5, 6: Shoulder-clamped & Wall-clamped Arm Reach / Calm Firearm Pose vs RagdollFunc (sv_control.lua:384-410, 499-528, 748-754)
		if ( !hasRagdollFunc )
		{
			bool spineInWater = spine is not null && IsBodyInWater( spine );
			Vector3 shoulderL = (lUpper is not null && IsFinite( lUpper.Position ))
				? lUpper.Position
				: ((spine?.MassCenter ?? Vector3.Zero) + eyeRot.Left * 7f);
			Vector3 shoulderR = (rUpper is not null && IsFinite( rUpper.Position ))
				? rUpper.Position
				: ((spine?.MassCenter ?? Vector3.Zero) + eyeRot.Right * 7f);

			// Block 4: Left Arm Reach / Rifle Forend Support (never fight an active left-hand weld!)
			bool wantReachL = !HasLeftWeld && ((!holdingGun && (ply.NetInputAttack1 || (holdingMelee && (ply.NetInputUse || ply.NetInputAttack2))))
				|| (holdingGun && !isPistol && gunUseActive && (!ply.IsRestingBipod || MathF.Abs( move.x ) > 0.1f)));
			if ( wantReachL && !org.LArmAmputated )
			{
				float force = MathF.Max( 1f - org.LArm / 1.3f, 0f );
				if ( holdingGun )
				{
					// Calm shoulder-clamped rifle forend support underneath visual TPIK (zero wrist twist via bind-pose!)
					var aimTargetL = ClampReachOutsideWalls( shoulderL, shoulderL + eyeRot.Forward * 18f + eyeRot.Right * 3f - eyeRot.Up * 2f );
					var dirL = (aimTargetL - shoulderL).LengthSquared > 1e-4f ? (aimTargetL - shoulderL).Normal : eyeRot.Forward;
					ComputeReachArmRotations( ragModel, IsValveRagdoll, isLeft: true, dirL, eyeRot.Up, palmDownWeight: -0.35f, palmInwardWeight: 0.94f, out var uRotL, out var fRotL, out var hRotL );
					ApplyShadowControl( lUpper, null, uRotL, 0.05f, 360f * force, 120f, 0f, 0f, 0.9f, pwr, dt );
					ApplyShadowControl( lLower, null, fRotL, 0.05f, 360f * force, 120f, 0f, 0f, 0.9f, pwr, dt );
					if ( lhand is not null )
						ApplyShadowControl( lhand, aimTargetL, hRotL, 0.045f, 420f, 130f, 260f, 110f, 0.92f, pwr, dt, spine, pelvis );
				}
				else
				{
					// Full straight anatomical reach (~28 HU shoulder-to-hand, forearm midpoint at 0.65 / ~17.8 HU) with 0 deg elbow bend!
					// Dual forearm+hand linear servos with exact Newton's 3rd Law counter-impulses (0 jetpack slide!) overcome arm gravity cleanly.
					var reachDirL = (eyeRot.Forward + eyeRot.Left * 0.14f - eyeRot.Up * 0.04f).Normal;
					var reachTargetL = ClampReachOutsideWalls( shoulderL, shoulderL + reachDirL * 28.0f );
					var effDeltaL = reachTargetL - shoulderL;
					float reachDistL = effDeltaL.Length;
					var effDirL = reachDistL > 1e-2f ? (effDeltaL / reachDistL) : reachDirL;
					var foreTargetL = ClampReachOutsideWalls( shoulderL, shoulderL + effDirL * MathF.Min( reachDistL * 0.65f, 17.8f ) );
					ComputeReachArmRotations( ragModel, IsValveRagdoll, isLeft: true, effDirL, eyeRot.Up, palmDownWeight: 0.94f, palmInwardWeight: 0.34f, out var uRotL, out var fRotL, out var hRotL );
					ApplyShadowControl( lUpper, null, uRotL, 0.030f, 780f * force, 160f, 0f, 0f, 0.94f, pwr, dt );
					ApplyShadowControl( lLower, foreTargetL, fRotL, 0.030f, 760f * force, 160f, 460f * force, 140f, 0.94f, pwr, dt, spine, pelvis );
					if ( lhand is not null )
					{
						ApplyShadowControl( lhand, reachTargetL, hRotL, 0.025f, 740f, 170f, 580f, 170f, 0.95f, pwr, dt, spine, pelvis );
						// Exact sv_control.lua:401 water-swimming spine pull (water provides external drag reaction)
						if ( spineInWater )
							ApplyShadowControl( spine, lhand.MassCenter, null, 0.08f, 0f, 0f, 95f, 35f, 0.85f, pwr, dt );
					}
				}
			}

			// Block 5: Right Arm Reach / Firearm Grip Hold (never fight an active right-hand weld!)
			bool wantReachR = !HasRightWeld && ((!holdingGun && (ply.NetInputAttack2 || (holdingMelee && ply.NetInputUse)))
				|| (holdingGun && gunUseActive));
			if ( wantReachR && !org.RArmAmputated )
			{
				float force = MathF.Max( 1f - org.RArm / 1.3f, 0f );
				if ( holdingGun )
				{
					// Calm shoulder-clamped firearm grip pose in front of chest (zero wrist twist via bind-pose!)
					var aimTargetR = ClampReachOutsideWalls( shoulderR, shoulderR + eyeRot.Forward * (isPistol ? 17f : 15f) + eyeRot.Left * 2f - eyeRot.Up * 2f );
					var dirR = (aimTargetR - shoulderR).LengthSquared > 1e-4f ? (aimTargetR - shoulderR).Normal : eyeRot.Forward;
					ComputeReachArmRotations( ragModel, IsValveRagdoll, isLeft: false, dirR, eyeRot.Up, palmDownWeight: 0.25f, palmInwardWeight: 0.97f, out var uRotR, out var fRotR, out var hRotR );
					ApplyShadowControl( rUpper, null, uRotR, 0.05f, 360f * force, 120f, 0f, 0f, 0.9f, pwr, dt );
					ApplyShadowControl( rLower, null, fRotR, 0.05f, 360f * force, 120f, 0f, 0f, 0.9f, pwr, dt );
					if ( rhand is not null )
						ApplyShadowControl( rhand, aimTargetR, hRotR, 0.045f, 420f, 130f, 260f, 110f, 0.92f, pwr, dt, spine, pelvis );
				}
				else
				{
					// Full straight anatomical reach (~28 HU shoulder-to-hand, forearm midpoint at 0.65 / ~17.8 HU) with 0 deg elbow bend!
					// Dual forearm+hand linear servos with exact Newton's 3rd Law counter-impulses (0 jetpack slide!) overcome arm gravity cleanly.
					var reachDirR = (eyeRot.Forward + eyeRot.Right * 0.14f - eyeRot.Up * 0.04f).Normal;
					var reachTargetR = ClampReachOutsideWalls( shoulderR, shoulderR + reachDirR * 28.0f );
					var effDeltaR = reachTargetR - shoulderR;
					float reachDistR = effDeltaR.Length;
					var effDirR = reachDistR > 1e-2f ? (effDeltaR / reachDistR) : reachDirR;
					var foreTargetR = ClampReachOutsideWalls( shoulderR, shoulderR + effDirR * MathF.Min( reachDistR * 0.65f, 17.8f ) );
					ComputeReachArmRotations( ragModel, IsValveRagdoll, isLeft: false, effDirR, eyeRot.Up, palmDownWeight: 0.94f, palmInwardWeight: 0.34f, out var uRotR, out var fRotR, out var hRotR );
					ApplyShadowControl( rUpper, null, uRotR, 0.030f, 780f * force, 160f, 0f, 0f, 0.94f, pwr, dt );
					ApplyShadowControl( rLower, foreTargetR, fRotR, 0.030f, 760f * force, 160f, 460f * force, 140f, 0.94f, pwr, dt, spine, pelvis );
					if ( rhand is not null )
					{
						ApplyShadowControl( rhand, reachTargetR, hRotR, 0.025f, 740f, 170f, 580f, 170f, 0.95f, pwr, dt, spine, pelvis );
						// Exact sv_control.lua:519 water-swimming spine pull (water provides external drag reaction)
						if ( spineInWater )
							ApplyShadowControl( spine, rhand.MassCenter, null, 0.08f, 0f, 0f, 95f, 35f, 0.85f, pwr, dt );
					}
				}
			}

			// Holding stamina drain normalized to GMod 66.67Hz (dt / 0.015f) for exact sv_control.lua:568-576, 663-665 parity
			float stamTickScale = dt / 0.015f;
			if ( org.Stamina >= 65f ) _nextLowStamWarn = 0f;
			if ( ZConVars.FakeStamina && (IsGrabbingLeft || IsGrabbingRight) )
			{
				bool both = IsGrabbingLeft && IsGrabbingRight;
				float mult = (both ? 0.35f : 1.25f) * (onGround ? 0.25f : 1f);
				if ( IsGrabbingLeft ) org.StaminaSubAdd += 0.06f * _leftStamMod * mult * stamTickScale;
				if ( IsGrabbingRight ) org.StaminaSubAdd += 0.06f * _rightStamMod * mult * stamTickScale;
				if ( org.Stamina < 50f && now >= _nextLowStamWarn )
				{
					_nextLowStamWarn = now + 25f;
					ply.Notify( Game.Random.Int( 1, 2 ) == 1 ? "I'm at my limits here!" : "I can't hold much longer...", ZNotifyTone.Warn, 3.0f );
				}
			}

			// Active two-hand choking w/ broadcast flesh SFX & kill/guilt attribution (sv_control.lua:756-781)
			if ( IsGrabbingLeft && IsGrabbingRight && _leftChokeTarget.IsValid() && _leftChokeTarget == _rightChokeTarget )
			{
				_chokingTarget = _leftChokeTarget;
				var vPly = _chokingTarget.Player;
				var vOrg = vPly?.Organism;
				if ( vOrg.IsValid() && vOrg.Alive )
				{
					vOrg.Choking = true;
					vOrg.LastAttacker = ply.GameObject;
					vOrg.LastAttackerWeapon = "choking";
					vOrg.LastDeathCause = "Strangulation";
					if ( now >= _nextChokeHarm )
					{
						_nextChokeHarm = now + 0.5f;
						ZGameManager.Current?.OnPlayerHarmed( vPly, ply.GameObject, 0.35f, "choking" );
					}
					if ( !_playedChokeSfx )
					{
						_playedChokeSfx = true;
						BroadcastRagdollSfxRpc( 3, _chokingTarget.GetHeadTransform().Position, 0.7f, Game.Random.Float( 0.95f, 1.05f ) );
					}
					if ( vOrg.Otrub && !_notifiedChokeOtrub )
					{
						_notifiedChokeOtrub = true;
						ply.Notify( "They seem unresponsive.", ZNotifyTone.Neutral, 3f );
					}
				}
			}
			else
			{
				_chokingTarget = null;
			}

			// Block 7: Authoritative velocity-regulated W/S crawl pull, wall-parallel climb & push on grabbed hands ONLY!
			// Distributes pull cohesively across spine + pelvis + thighs so floor friction (~780 N·s/tick) and hanging
			// gravity (~1200 N·s/tick) are overcome decisively while projecting out into-wall components (0 slamming/thrashing!).
			if ( spine is not null && MathF.Abs( move.x ) > 0.1f && (IsGrabbingLeft || IsGrabbingRight) )
			{
				bool bothHands = IsGrabbingLeft && IsGrabbingRight;
				float handShare = bothHands ? 0.62f : 1.0f;
				Vector3 flatLook = eyeRot.Forward.WithZ( 0f );
				Vector3 horizDir = flatLook.LengthSquared > 1e-4f ? flatLook.Normal : eyeRot.Forward;
				var lThigh = GetBonePhysicsBody( "leg_upper_L" );
				var rThigh = GetBonePhysicsBody( "leg_upper_R" );

				void ApplyHandPull( bool left, PhysicsBody hand, PhysicsBody grabTarget, bool isWorldGrab, bool isKeyframed, Vector3 grabPoint, Vector3 grabNormal, float sMod )
				{
					if ( hand is null || !IsFinite( hand.MassCenter ) ) return;
					Vector3 toHand = hand.MassCenter - spine.MassCenter;
					float handDist = toHand.Length;
					Vector3 toHandDir = handDist > 1e-3f ? (toHand / handDist) : horizDir;
					bool climbingAbove = hand.MassCenter.z > spine.MassCenter.z + 4f;
					Vector3 safeNormal = (IsFinite( grabNormal ) && grabNormal.LengthSquared > 0.25f) ? grabNormal.Normal : Vector3.Up;
					bool isVertWall = isWorldGrab && MathF.Abs( safeNormal.z ) < 0.65f;

					if ( move.x > 0.1f )
					{
						// Match sv_control.lua:433-439, 455-461: straining W while grabbed drains stamina & aggravates broken/dislocated arm unconditionally
						if ( (left && (org.LArm >= 0.99f || org.LArmDislocation)) || (!left && (org.RArm >= 0.99f || org.RArmDislocation)) )
							org.PainAdd += dt * 5f;
						if ( ZConVars.FakeStamina )
							org.StaminaSubAdd += 0.05f * sMod * (onGround ? 0.25f : 1f) * stamTickScale;

						Vector3 pullDir;
						if ( isVertWall )
						{
							// Climb decisively parallel/upward along vertical walls & containers — NEVER battering-ram perpendicularly into concrete!
							pullDir = climbingAbove
								? Vector3.Lerp( toHandDir, Vector3.Up, 0.72f )
								: Vector3.Lerp( horizDir + Vector3.Up * 0.65f, Vector3.Up, 0.55f );
							float intoWall = Vector3.Dot( pullDir, -safeNormal );
							if ( intoWall > 0f ) pullDir += safeNormal * intoWall;
							pullDir = pullDir.LengthSquared > 0.04f ? pullDir.Normal : Vector3.Up;
						}
						else
						{
							pullDir = climbingAbove
								? Vector3.Lerp( toHandDir, eyeRot.Forward, 0.35f ).Normal
								: (horizDir + Vector3.Up * 0.28f).Normal;
						}

						// Also project out any wall right in front of the chest (corners / rotated containers)
						if ( Scene.IsValid() )
						{
							var wallAhead = Scene.Trace.Sphere( 4f, spine.MassCenter, spine.MassCenter + pullDir * 14f )
								.IgnoreGameObjectHierarchy( RagdollObject )
								.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup", "weapon", "noclip" ).Run();
							if ( wallAhead.Hit && !wallAhead.StartedSolid && MathF.Abs( wallAhead.Normal.z ) < 0.65f )
							{
								float intoAhead = Vector3.Dot( pullDir, -wallAhead.Normal );
								if ( intoAhead > 0f ) pullDir += wallAhead.Normal * intoAhead;
								if ( pullDir.LengthSquared < 0.04f ) return;
								pullDir = pullDir.Normal;
							}
						}

						float alignDot = Vector3.Dot( toHandDir, pullDir );
						// Smooth velocity-regulated alignment + anti-bungee stretch cutoff past extended arm reach
						float align = isVertWall
							? Math.Clamp( (grabPoint.z - spine.MassCenter.z + 14f) / 14f, 0.25f, 1f )
							: Math.Clamp( alignDot + 0.25f, 0f, 1f );
						if ( handDist > 26f && alignDot < 0.10f && (!isVertWall || !climbingAbove) ) align = 0f;
						if ( align <= 0.01f ) return;

						float targetSpd = (isVertWall ? (bothHands ? 130f : 95f) : (bothHands ? 175f : 130f)) * pwr * align;
						float curAlong = Vector3.Dot( spine.Velocity, pullDir );
						float deficit = MathF.Max( targetSpd - curAlong, 0f );
						float dvStep = 0f;
						if ( deficit > 0.5f )
						{
							if ( isVertWall )
							{
								float gravComp = pullDir.z > 0.25f ? (20f * pullDir.z * align) : 0f;
								dvStep = MathF.Min( deficit * 0.85f + gravComp, 54f ) * handShare * PullImpulseScale;
							}
							else
							{
								dvStep = MathF.Min( MathF.Max( deficit * 0.90f, 24f * align ), 64f ) * handShare * PullImpulseScale;
							}
						}

						if ( dvStep > 0.05f )
						{
							if ( isWorldGrab || isKeyframed || grabTarget is null )
							{
								void PullPart( PhysicsBody pb, float weight, float maxImp )
								{
									if ( pb is null || !float.IsFinite( pb.Mass ) || pb.Mass <= 0.1f ) return;
									var imp = ClampLen( pullDir * (dvStep * pb.Mass * weight), maxImp );
									if ( IsFinite( imp ) && imp.LengthSquared > 1e-4f )
									{
										pb.Sleeping = false;
										pb.ApplyImpulse( imp );
									}
								}
								PullPart( spine, 1.0f, isVertWall ? 1350f : 1700f );
								PullPart( pelvis, 0.95f, isVertWall ? 1150f : 1450f );
								float thighW = isVertWall ? 0.55f : 0.48f;
								float thighCap = isVertWall ? 520f : 600f;
								PullPart( lThigh, thighW, thighCap );
								PullPart( rThigh, thighW, thighCap );
							}
							else if ( float.IsFinite( grabTarget.Mass ) && grabTarget.Mass > 0.05f )
							{
								// Dynamic prop / corpse / ragdoll grab: true reduced-mass pull (no 4kg floor launching light props!)
								float effMass = (spine.Mass * grabTarget.Mass) / MathF.Max( spine.Mass + grabTarget.Mass, 0.1f );
								float maxDynImp = MathF.Min( 520f, grabTarget.Mass * 45f );
								var dynImp = ClampLen( pullDir * (dvStep * effMass * 1.15f), maxDynImp );
								if ( IsFinite( dynImp ) && dynImp.LengthSquared > 1e-4f )
								{
									spine.Sleeping = false; grabTarget.Sleeping = false;
									spine.ApplyImpulse( dynImp );
									grabTarget.ApplyImpulse( -dynImp );
								}
							}
						}
					}
					else if ( move.x < -0.1f )
					{
						// Match sv_control.lua:477-479, 493-495: pushing S aggravates broken/dislocated arm (no extra stamina.subadd in Lua)
						if ( (left && (org.LArm >= 0.99f || org.LArmDislocation)) || (!left && (org.RArm >= 0.99f || org.RArmDislocation)) )
							org.PainAdd += dt * 5f;

						Vector3 pushDir = (-horizDir + Vector3.Up * 0.14f).Normal;
						if ( isVertWall )
						{
							var awayWall = (safeNormal.WithZ( 0f ).LengthSquared > 0.04f ? safeNormal.WithZ( 0f ).Normal : safeNormal) + Vector3.Up * 0.14f;
							pushDir = Vector3.Lerp( pushDir, awayWall.Normal, 0.6f ).Normal;
						}
						// Project out any back-wall behind torso (hallways / tight corners)
						if ( Scene.IsValid() )
						{
							var wallBehind = Scene.Trace.Sphere( 4f, spine.MassCenter, spine.MassCenter + pushDir * 16f )
								.IgnoreGameObjectHierarchy( RagdollObject )
								.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup", "weapon", "noclip" ).Run();
							if ( wallBehind.Hit && !wallBehind.StartedSolid && MathF.Abs( wallBehind.Normal.z ) < 0.65f )
							{
								float intoBack = Vector3.Dot( pushDir, -wallBehind.Normal );
								if ( intoBack > 0f ) pushDir += wallBehind.Normal * intoBack;
								if ( pushDir.LengthSquared < 0.04f ) return;
								pushDir = pushDir.Normal;
							}
						}

						// Exact sv_control.lua:472 proximity falloff + max-reach cutoff so S push never whips head/spine!
						float distFactor = MathF.Min( 10f / MathF.Max( handDist, 2f ), 1f );
						if ( handDist > 21f && Vector3.Dot( -toHandDir, pushDir ) > 0.2f ) distFactor = 0f;
						if ( distFactor <= 0.01f ) return;

						float targetSpd = (bothHands ? 105f : 82f) * pwr * distFactor;
						float curAlong = Vector3.Dot( spine.Velocity, pushDir );
						float deficit = MathF.Max( targetSpd - curAlong, 0f );
						float dvStep = deficit > 0.5f
							? MathF.Min( MathF.Max( deficit * 0.70f, 14f * distFactor ), 38f ) * handShare * PullImpulseScale
							: 0f;

						if ( dvStep > 0.05f )
						{
							if ( isWorldGrab || isKeyframed || grabTarget is null )
							{
								var spineImp = ClampLen( pushDir * (dvStep * spine.Mass), 950f );
								if ( IsFinite( spineImp ) && spineImp.LengthSquared > 1e-4f )
								{
									spine.Sleeping = false;
									spine.ApplyImpulse( spineImp );
								}
								if ( pelvis is not null && float.IsFinite( pelvis.Mass ) && pelvis.Mass > 0.1f )
								{
									var pelImp = ClampLen( pushDir * (dvStep * pelvis.Mass * 0.85f), 800f );
									if ( IsFinite( pelImp ) && pelImp.LengthSquared > 1e-4f )
									{
										pelvis.Sleeping = false;
										pelvis.ApplyImpulse( pelImp );
									}
								}
							}
							else if ( float.IsFinite( grabTarget.Mass ) && grabTarget.Mass > 0.05f )
							{
								float effMass = (spine.Mass * grabTarget.Mass) / MathF.Max( spine.Mass + grabTarget.Mass, 0.1f );
								float maxDynImp = MathF.Min( 420f, grabTarget.Mass * 40f );
								var dynImp = ClampLen( pushDir * (dvStep * effMass * 1.15f), maxDynImp );
								if ( IsFinite( dynImp ) && dynImp.LengthSquared > 1e-4f )
								{
									spine.Sleeping = false; grabTarget.Sleeping = false;
									spine.ApplyImpulse( dynImp );
									grabTarget.ApplyImpulse( -dynImp );
								}
							}
						}
					}
				}

				if ( IsGrabbingLeft ) ApplyHandPull( true, lhand, _leftGrabBody, _leftGrabIsWorld, _leftGrabIsKeyframed, _leftGrabPoint, _leftGrabNormal, _leftStamMod );
				if ( IsGrabbingRight ) ApplyHandPull( false, rhand, _rightGrabBody, _rightGrabIsWorld, _rightGrabIsKeyframed, _rightGrabPoint, _rightGrabNormal, _rightStamMod );
			}

			// Gentle grab-stability velocity damper: prevents Rubikon wall/corner contact jitter from snowballing into violent whip!
			if ( grabbingAny )
			{
				static void DampBody( PhysicsBody pb, float maxLin, float maxAng )
				{
					if ( pb is null ) return;
					if ( maxLin > 0f && IsFinite( pb.Velocity ) && pb.Velocity.LengthSquared > maxLin * maxLin )
						pb.Velocity = Vector3.Lerp( pb.Velocity, ClampLen( pb.Velocity, maxLin ), 0.55f );
					if ( maxAng > 0f && IsFinite( pb.AngularVelocity ) && pb.AngularVelocity.LengthSquared > maxAng * maxAng )
						pb.AngularVelocity = Vector3.Lerp( pb.AngularVelocity, ClampLen( pb.AngularVelocity, maxAng ), 0.65f );
				}
				if ( IsGrabbingLeft ) { DampBody( lhand, 160f, 7.5f ); DampBody( lLower, 180f, 7.5f ); DampBody( lUpper, 190f, 7.5f ); }
				if ( IsGrabbingRight ) { DampBody( rhand, 160f, 7.5f ); DampBody( rLower, 180f, 7.5f ); DampBody( rUpper, 190f, 7.5f ); }
				if ( grabbingAnyWorld )
				{
					DampBody( spine, 210f, 6.5f );
					DampBody( pelvis, 210f, 6.5f );
					DampBody( head, 210f, 7.5f );
				}
			}
		}
		else
		{
			if ( ply.NetInputAttack2 )
			{
				// Block 6: RagdollFunc (medicine/bandage -> R_Hand rotated Fwd 180, walkie-talkie -> L_Hand)
				bool walkie = activeDef?.Id == "weapon_walkie_talkie";
				var hand = walkie ? lhand : rhand;
				var upper = walkie ? lUpper : rUpper;
				if ( hand is not null && ((walkie && !org.LArmAmputated) || (!walkie && !org.RArmAmputated)) )
				{
					var shoulder = (upper is not null && IsFinite( upper.Position ))
						? upper.Position
						: ((spine?.MassCenter ?? hand.MassCenter) + (walkie ? eyeRot.Left : eyeRot.Right) * 7f);
					var pos = ClampReachOutsideWalls( shoulder, shoulder + eyeRot.Forward * (walkie ? 14f : 18f) );
					var rot = walkie ? eyeRot : RotateAroundWorld( eyeRot, eyeRot.Forward, 180f );
					ApplyShadowControl( hand, pos, rot, 0.05f, 260f, 80f, 200f, 80f, 0.9f, pwr, dt, spine, pelvis );
				}
			}
		}

		// Block 8: A/D floor rolling around longitudinal spine axis (smooth tactical roll when !wantAlign && !grabbingAny,
		// faster stop-drop-and-roll + clamped face cover when org.IsOnFire!)
		if ( rollingFloor && spine is not null && IsFinite( spine.Rotation ) )
		{
			if ( org.IsOnFire && grabbingAny )
			{
				ReleaseGrabs();
				grabbingAny = grabbingAnyWorld = grabbingAnyWall = false;
			}
			// move.y > 0 = left (A), move.y < 0 = right (D) in s&box AnalogMove
			Vector3 rollAxis = IsValveRagdoll ? spine.Rotation.Forward : spine.Rotation.Up;
			float rollDeg = (move.y > 0f ? -1f : 1f) * (org.IsOnFire ? 48f : 38f);
			var rollTarget = RotateAroundWorld( spine.Rotation, rollAxis, rollDeg );
			float rollMaxAng = org.IsOnFire ? 540f : 320f;
			ApplyShadowControl( spine, null, rollTarget, 0.055f, rollMaxAng, 110f, 0f, 0f, 0.88f, pwr, dt );
			if ( pelvis is not null && IsFinite( pelvis.Rotation ) )
			{
				// ValveBiped pelvis.Forward points sideways. Both halves roll about the spine.
				var pelRollTarget = RotateAroundWorld( pelvis.Rotation, rollAxis, rollDeg * 0.85f );
				ApplyShadowControl( pelvis, null, pelRollTarget, 0.07f, rollMaxAng * 0.72f, 90f, 0f, 0f, 0.88f, pwr, dt );
			}
			if ( org.IsOnFire )
			{
				if ( head is not null && IsFinite( head.MassCenter ) && IsFinite( head.Rotation ) )
				{
					// ValveBiped Head1: +Right points out the face -> cover the face cleanly with clamped speed & counterBody
					var cover = head.MassCenter + (IsValveRagdoll ? head.Rotation.Right : head.Rotation.Up) * 8f;
					if ( lhand is not null && !IsGrabbingLeft && !org.LArmAmputated )
						ApplyShadowControl( lhand, cover, null, 0.05f, 0f, 0f, 220f, 80f, 0.9f, pwr, dt, spine, pelvis );
					if ( rhand is not null && !IsGrabbingRight && !org.RArmAmputated )
						ApplyShadowControl( rhand, cover, null, 0.05f, 0f, 0f, 220f, 80f, 0.9f, pwr, dt, spine, pelvis );
				}
				if ( Game.Random.Int( 1, 100 ) == 1 )
				{
					org.BurnUntil = now;
					ply.Notify( "Put out the flames!", ZNotifyTone.Good, 3f );
				}
			}
		}

		// Block 9: Strong Ctrl leg tuck & explosive alternating kicks (sv_control.lua:836-893)
		// Independent hinge-aligned thigh/calf rotations (eliminating the 30-deg R_Calf knee jam) + calibrated
		// Rubikon torque for 10.2kg thighs & 5.0kg calves + Newton's-3rd-Law linear knee/foot drive (0 jetpack!).
		if ( ply.NetInputDuck && org.Spine1 < 1f )
		{
			var legBase = RotateAroundWorld( angles2Rot, angles2Rot.Forward, -90f );
			if ( holdingGun )
				legBase = RotateAroundWorld( legBase, legBase.Up, -legBase.Angles().pitch - 30f );

			bool kickR = ply.NetInputAttack2 && !holdingGun;
			bool kickL = ply.NetInputAttack1 && !holdingGun;

			float forceR = MathF.Max( 1f - org.RLeg / 1.35f, 0.25f );
			float forceL = MathF.Max( 1f - org.LLeg / 1.35f, 0.25f );

			// ValveBiped Thigh/Calf bind frame: +Forward = bone length toward knee/foot, +Up = knee hinge (+Left_char), +Right = +Up_leg
			var rThighRot = RotateAroundWorld( legBase, legBase.Right, -14f );
			if ( kickR ) rThighRot = RotateAroundWorld( rThighRot, rThighRot.Up, 28f );
			var rCalfRot = kickR ? rThighRot : RotateAroundWorld( rThighRot, rThighRot.Up, 95f );

			var lThighRot = RotateAroundWorld( legBase, legBase.Right, 14f );
			if ( kickL ) lThighRot = RotateAroundWorld( lThighRot, lThighRot.Up, 28f );
			var lCalfRot = kickL ? lThighRot : RotateAroundWorld( lThighRot, lThighRot.Up, 95f );

			var rThigh = GetBonePhysicsBody( "leg_upper_R" );
			var lThigh = GetBonePhysicsBody( "leg_upper_L" );
			var rCalf = GetBonePhysicsBody( "leg_lower_R" );
			var lCalf = GetBonePhysicsBody( "leg_lower_L" );
			var rFoot = GetBonePhysicsBody( "ValveBiped.Bip01_R_Foot" );
			var lFoot = GetBonePhysicsBody( "ValveBiped.Bip01_L_Foot" );

			Vector3 pelPos = (pelvis is not null && IsFinite( pelvis.MassCenter )) ? pelvis.MassCenter : (spine?.MassCenter ?? Vector3.Zero);
			Vector3 hipRight = eyeRot.Right;
			Vector3 hipR = pelPos + hipRight * 4.2f;
			Vector3 hipL = pelPos - hipRight * 4.2f;

			// Right leg: strong angular + Newton's-3rd-Law linear knee/calf/foot drive
			float angSpdR = (kickR ? 1050f : 680f) * forceR;
			float dampDegR = kickR ? 240f : 180f;
			float tR = kickR ? 0.015f : 0.025f;
			float dampR = kickR ? 0.96f : 0.94f;
			Vector3 kneeR = ClampReachOutsideWalls( hipR, hipR + rThighRot.Forward * 16.0f );
			if ( rThigh is not null )
			{
				Vector3 thighMidR = ClampReachOutsideWalls( hipR, hipR + rThighRot.Forward * 8.5f );
				ApplyShadowControl( rThigh, thighMidR, rThighRot, tR, angSpdR, dampDegR, (kickR ? 520f : 380f) * forceR, 140f, dampR, pwr, dt, pelvis, spine );
			}
			if ( !org.RLegAmputated )
			{
				Vector3 calfMidR = ClampReachOutsideWalls( hipR, kneeR + rCalfRot.Forward * 8.5f );
				Vector3 footTargetR = ClampReachOutsideWalls( hipR, kneeR + rCalfRot.Forward * 16.5f );
				if ( rCalf is not null )
					ApplyShadowControl( rCalf, calfMidR, rCalfRot, tR, angSpdR, dampDegR, (kickR ? 740f : 440f) * forceR, 170f, dampR, pwr, dt, pelvis, spine );
				if ( rFoot is not null )
					ApplyShadowControl( rFoot, footTargetR, null, tR, 0f, 0f, (kickR ? 820f : 480f) * forceR, 180f, dampR, pwr, dt, pelvis, spine );
			}

			// Left leg: strong angular + Newton's-3rd-Law linear knee/calf/foot drive
			float angSpdL = (kickL ? 1050f : 680f) * forceL;
			float dampDegL = kickL ? 240f : 180f;
			float tL = kickL ? 0.015f : 0.025f;
			float dampL = kickL ? 0.96f : 0.94f;
			Vector3 kneeL = ClampReachOutsideWalls( hipL, hipL + lThighRot.Forward * 16.0f );
			if ( lThigh is not null )
			{
				Vector3 thighMidL = ClampReachOutsideWalls( hipL, hipL + lThighRot.Forward * 8.5f );
				ApplyShadowControl( lThigh, thighMidL, lThighRot, tL, angSpdL, dampDegL, (kickL ? 520f : 380f) * forceL, 140f, dampL, pwr, dt, pelvis, spine );
			}
			if ( !org.LLegAmputated )
			{
				Vector3 calfMidL = ClampReachOutsideWalls( hipL, kneeL + lCalfRot.Forward * 8.5f );
				Vector3 footTargetL = ClampReachOutsideWalls( hipL, kneeL + lCalfRot.Forward * 16.5f );
				if ( lCalf is not null )
					ApplyShadowControl( lCalf, calfMidL, lCalfRot, tL, angSpdL, dampDegL, (kickL ? 740f : 440f) * forceL, 170f, dampL, pwr, dt, pelvis, spine );
				if ( lFoot is not null )
					ApplyShadowControl( lFoot, footTargetL, null, tL, 0f, 0f, (kickL ? 820f : 480f) * forceL, 180f, dampL, pwr, dt, pelvis, spine );
			}

			if ( org.LLeg >= 1f || org.RLeg >= 1f )
				org.PainAdd += dt * 2f * (org.LLeg + org.RLeg);
		}

		// Block 10: High-speed airborne flailing > 350 HU/s (sv_control.lua:895-935)
		// Suppressed whenever anchored to static world or grounded so wall-grab bumps NEVER trigger a flail seizure!
		float spd = spine?.Velocity.Length ?? vellen;
		if ( spd > 350f && !grabbingAnyWorld && !onGround )
		{
			if ( grabbingAny ) ReleaseGrabs();
			float mul = Math.Clamp( (spd - 350f) / 750f, 0.1f, 2.5f );
			float damp = 500f * mul;
			float angSpd = 950f * mul;
			float rand = MathF.Min( 360f * mul, 360f );
			void Flail( string bn, float scale )
				=> ApplyShadowControl( GetBonePhysicsBody( bn ), null, ZMath.AngleRand( -rand, rand ).ToRotation(), 0.001f, angSpd * scale, damp, 0f, 0f, 0.9f, pwr, dt );

			if ( !IsGrabbingRight ) { Flail( "arm_upper_R", 1f ); Flail( "arm_lower_R", 2f ); Flail( "hand_R", 2f ); }
			if ( !IsGrabbingLeft ) { Flail( "arm_upper_L", 1f ); Flail( "arm_lower_L", 2f ); Flail( "hand_L", 2f ); }
			Flail( "leg_upper_R", 1f ); Flail( "leg_lower_R", 1f );
			Flail( "leg_upper_L", 1f ); Flail( "leg_lower_L", 1f );
			Flail( "head", 0.25f );
		}
	}

	private void TickActiveStandUpBlend( ModelPhysics mp, ZPlayer ply, float dt, bool isRagdollCombat )
	{
		var src = ply.HasGModBody ? ply.GModBodyRenderer : ply.BodyRenderer;
		if ( !src.IsValid() || mp.Model is null ) return;
		var retarget = ply.HasGModBody && ply.Retarget.IsValid() ? ply.Retarget : null;
		float linMul = isRagdollCombat ? 1f : 0.25f;
		float dampMul = isRagdollCombat ? 1f : 0.75f;
		float now = Time.Now;
		var allBones = mp.Model.Bones.AllBones;
		var boneList = allBones as IReadOnlyList<BoneCollection.Bone>;
		foreach ( var part in mp.Bodies )
		{
			var pb = part.Component.IsValid() ? part.Component.PhysicsBody : null;
			if ( pb is null ) continue;
			BoneCollection.Bone bone = (boneList is not null && part.Bone >= 0 && part.Bone < boneList.Count && boneList[part.Bone].Index == part.Bone)
				? boneList[part.Bone]
				: null;
			if ( bone is null )
			{
				foreach ( var b in allBones ) { if ( b.Index == part.Bone ) { bone = b; break; } }
			}
			if ( bone is null ) continue;
			if ( isRagdollCombat )
			{
				if ( HasLeftWeld && (bone.Name.Contains( "L_Hand", StringComparison.OrdinalIgnoreCase ) || bone.Name.Contains( "hand_L", StringComparison.OrdinalIgnoreCase )) )
					continue;
				if ( HasRightWeld && (bone.Name.Contains( "R_Hand", StringComparison.OrdinalIgnoreCase ) || bone.Name.Contains( "hand_R", StringComparison.OrdinalIgnoreCase )) )
					continue;
			}
			Transform targetTx;
			bool gotTarget = (retarget is not null && retarget.TryGetValveBoneWorld( bone.Name, out targetTx ))
				|| ZBoneUtil.TryGetBoneTransform( src, bone.Name, out targetTx );
			if ( !gotTarget || !IsFinite( targetTx.Position ) || !IsFinite( targetTx.Rotation ) ) continue;
			float m = pb.Mass / 5f;
			// Exact sv_control.lua:209-219: 2-second localized limpness on damaged bones
			float hitScale = 1f;
			if ( isRagdollCombat && (_hitBones.TryGetValue( bone.Name, out float hitUntil ) || _hitBones.TryGetValue( ZBoneUtil.Sanitize( bone.Name ), out hitUntil )) && hitUntil > now )
				hitScale = (2f - Math.Clamp( hitUntil - now, 0f, 2f )) / 2f;
			ApplyShadowControl( pb, targetTx.Position, targetTx.Rotation, 0.01f,
				250f * linMul * m * hitScale, 100f * dampMul * m * hitScale,
				250f * linMul * m * hitScale, 100f * dampMul * m * hitScale,
				0.9f, 1f, dt );
		}
	}

	private static bool IsRoughHardSurface( Surface surface )
	{
		string sn = surface?.ResourceName?.ToLowerInvariant() ?? "";
		if ( string.IsNullOrEmpty( sn ) ) return false;
		return sn.Contains( "concrete" ) || sn.Contains( "metal" ) || sn.Contains( "asphalt" )
			|| sn.Contains( "glass" ) || sn.Contains( "rock" ) || sn.Contains( "stone" )
			|| sn.Contains( "brick" ) || sn.Contains( "tile" ) || sn.Contains( "gravel" )
			|| sn.Contains( "plaster" );
	}

	/// <summary>
	/// Real Rubikon collision handler attached to every ragdoll bone (Head, Chest, Pelvis, Arms, Legs):
	/// handles relative velocity (including stationary ragdoll struck by fast props), world-only FallFoley,
	/// moderate body/limb thuds, material-accurate roughSurface check, and all-limb impact damage.
	/// </summary>
	internal void HandleBodyCollision( string boneName, ZHitGroup hg, Collision collision )
	{
		if ( !Networking.IsHost || !IsValid || !IsFaked ) return;
		var ply = Player;
		var org = ply?.Organism;
		if ( !org.IsValid() || !org.Alive ) return;

		// Ignore self-collisions between our own ragdoll bones
		if ( RagdollObject.IsValid() && collision.Other.GameObject.IsValid()
			&& collision.Other.GameObject.Root == RagdollObject.Root )
			return;

		float normalSpd = MathF.Abs( collision.Contact.NormalSpeed );
		float contactSpd = collision.Contact.Speed.Length;
		Vector3 selfVel = collision.Self.Body?.Velocity ?? Vector3.Zero;
		Vector3 otherVel = collision.Other.Body?.Velocity ?? Vector3.Zero;
		float relSpd = IsFinite( selfVel ) && IsFinite( otherVel ) ? (selfVel - otherVel).Length : 0f;
		float spd = MathF.Max( MathF.Max( normalSpd, contactSpd ), relSpd );
		if ( !float.IsFinite( spd ) || spd < 120f ) return;

		var hitPos = IsFinite( collision.Contact.Point ) ? collision.Contact.Point : GetPelvisPosition();
		var hitNormal = (IsFinite( collision.Contact.Normal ) && collision.Contact.Normal.LengthSquared > 1e-4f)
			? collision.Contact.Normal.Normal : Vector3.Up;
		bool isWorld = collision.Other.Body is null || collision.Other.Body.BodyType == PhysicsBodyType.Static;
		float hitMass = collision.Other.Body?.Mass ?? 0f;
		bool roughSurface = IsRoughHardSurface( collision.Other.Surface );
		float now = Time.Now;

		// Suppress micro-bounce thuds & self-impact damage on actively grabbed arms while torso isn't slamming at speed
		var spinePb = GetBonePhysicsBody( "spine_2" ) ?? GetBonePhysicsBody( "pelvis" );
		float torsoSpd = (spinePb is not null && IsFinite( spinePb.Velocity )) ? spinePb.Velocity.Length : 0f;
		bool isGrabbedArmHit = (IsGrabbingLeft && hg == ZHitGroup.LeftArm) || (IsGrabbingRight && hg == ZHitGroup.RightArm);
		if ( isGrabbedArmHit && torsoSpd < 240f ) return;

		// World-only FallFoley (fake/sv_tier_0.lua:1187-1203) & moderate body/limb impact thuds (#176)
		if ( isWorld && (normalSpd >= 406f || spd * spd >= 165000f) && now >= _nextFallFoley )
		{
			_nextFallFoley = now + 1.0f;
			_nextBodyThud = now + 0.35f;
			BroadcastRagdollSfxRpc( 4, hitPos, 0.75f, Game.Random.Float( 0.95f, 1.15f ) );
		}
		else if ( spd >= 120f && normalSpd >= 70f && now >= _nextBodyThud )
		{
			_nextBodyThud = now + 0.25f;
			float vol = Math.Clamp( (spd - 100f) / 300f, 0.2f, 0.82f );
			BroadcastRagdollSfxRpc( 6, hitPos, vol, Game.Random.Float( 0.92f, 1.08f ) );
		}

		// Multi-bone impact damage on ALL bones including arms & legs (sv_input.lua:1370-1542)
		// Require genuine perpendicular normalSpd >= 240 HU/s on static world walls so tangential grab scrapes NEVER deal fracture/bleed dmg!
		if ( spd < 350f || (isWorld && normalSpd < 240f) || now < _nextImpactDmg ) return;

		float ndot = Math.Clamp( normalSpd / MathF.Max( spd, 1f ), 0f, 1f );
		float spineFwdDot = -1f;
		if ( hg is ZHitGroup.Chest or ZHitGroup.Stomach or ZHitGroup.Pelvis && collision.Self.Body is { } selfPb && IsFinite( selfPb.Rotation ) )
		{
			// Exact sv_input.lua:1453-1454: axial spine orientation dot passed to ApplyRagdollImpact
			spineFwdDot = MathF.Abs( Vector3.Dot( selfPb.Rotation.Forward, hitNormal ) );
		}
		if ( ndot < 0.25f ) return;

		// Pass true elapsed DeltaTime since last impact & axial spineForwardDot (sv_input.lua:1385, 1453-1454)
		float impactDt = Math.Clamp( now - _lastImpactTime, 0.05f, 2.0f );
		_lastImpactTime = now;
		_nextImpactDmg = now + 0.25f;
		org.ApplyRagdollImpact( hg, spd, ndot, !isWorld, hitMass, hitPos, roughSurface, impactDt, spineFwdDot );
		if ( hg == ZHitGroup.Head && org.Spine3 >= 0.8f && !IsNeckBroken )
			BreakNeck();
	}

	private void TickImpactDamageAndFoley( ZOrganism org, PhysicsBody spine, PhysicsBody head, PhysicsBody pelvis, float now )
	{
		if ( spine is not null && spine.Velocity.LengthSquared >= 165000f && now >= _nextFallFoley )
		{
			var tr = Scene.Trace.Ray( spine.MassCenter, spine.MassCenter + spine.Velocity.Normal * 16f )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			if ( tr.Hit && (tr.Body is null || tr.Body.BodyType == PhysicsBodyType.Static) )
			{
				_nextFallFoley = now + 1.0f;
				BroadcastRagdollSfxRpc( 4, tr.HitPosition, 0.75f, Game.Random.Float( 0.95f, 1.15f ) );
			}
		}

		if ( now < _nextImpactDmg ) return;
		bool TryImpact( PhysicsBody pb, ZHitGroup hg, float reach )
		{
			if ( pb is null ) return false;
			float spd = pb.Velocity.Length;
			if ( spd < 350f ) return false;
			var dir = pb.Velocity / spd;
			var tr = Scene.Trace.Ray( pb.MassCenter, pb.MassCenter + dir * reach )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			if ( !tr.Hit ) return false;
			float ndot = MathF.Abs( Vector3.Dot( dir, tr.Normal ) );
			if ( ndot < 0.25f ) return false;
			float spineFwdDot = (hg is ZHitGroup.Chest or ZHitGroup.Stomach or ZHitGroup.Pelvis && IsFinite( pb.Rotation ))
				? MathF.Abs( Vector3.Dot( pb.Rotation.Forward, tr.Normal ) )
				: -1f;
			bool isWorld = tr.Body is null || tr.Body.BodyType == PhysicsBodyType.Static;
			float hitMass = tr.Body?.Mass ?? 0f;
			bool rough = IsRoughHardSurface( tr.Surface );
			float impactDt = Math.Clamp( now - _lastImpactTime, 0.05f, 2.0f );
			_lastImpactTime = now;
			_nextImpactDmg = now + 0.25f;
			org.ApplyRagdollImpact( hg, spd, ndot, !isWorld, hitMass, tr.HitPosition, rough, impactDt, spineFwdDot );
			if ( hg == ZHitGroup.Head && org.Spine3 >= 0.8f && !IsNeckBroken )
				BreakNeck();
			return true;
		}
		if ( !TryImpact( head, ZHitGroup.Head, 14f ) )
			if ( !TryImpact( spine, ZHitGroup.Chest, 16f ) )
				if ( !TryImpact( pelvis, ZHitGroup.Stomach, 16f ) )
					if ( !TryImpact( GetBonePhysicsBody( "leg_lower_L" ), ZHitGroup.LeftLeg, 12f ) )
						if ( !TryImpact( GetBonePhysicsBody( "leg_lower_R" ), ZHitGroup.RightLeg, 12f ) )
							if ( IsGrabbingLeft || !TryImpact( GetBonePhysicsBody( "arm_lower_L" ), ZHitGroup.LeftArm, 12f ) )
								if ( !IsGrabbingRight ) TryImpact( GetBonePhysicsBody( "arm_lower_R" ), ZHitGroup.RightArm, 12f );
	}

	private void UpdateHandGrab( bool left, bool wantGrab, ZPlayer ply, Rotation eyeRot, ZFakeRagdoll chokeCand, PhysicsBody chokeHead, float dt, float now )
	{
		bool grabbing = left ? IsGrabbingLeft : IsGrabbingRight;
		ref Vector3 point = ref (left ? ref _leftGrabPoint : ref _rightGrabPoint);
		ref Vector3 grabNormal = ref (left ? ref _leftGrabNormal : ref _rightGrabNormal);
		ref Vector3 grabLocalAnchor = ref (left ? ref _leftGrabLocalAnchor : ref _rightGrabLocalAnchor);
		ref float cd = ref (left ? ref _leftGrabCd : ref _rightGrabCd);
		ref float stamMod = ref (left ? ref _leftStamMod : ref _rightStamMod);
		ref PhysicsBody targetBody = ref (left ? ref _leftGrabBody : ref _rightGrabBody);
		ref GameObject targetObj = ref (left ? ref _leftGrabObj : ref _rightGrabObj);
		ref bool grabIsWorld = ref (left ? ref _leftGrabIsWorld : ref _rightGrabIsWorld);
		ref bool grabIsKeyframed = ref (left ? ref _leftGrabIsKeyframed : ref _rightGrabIsKeyframed);
		ref ZDoor grabDoor = ref (left ? ref _leftGrabDoor : ref _rightGrabDoor);
		ref Rotation grabDoorRot = ref (left ? ref _leftGrabDoorRot : ref _rightGrabDoorRot);
		ref ZFakeRagdoll chokeRef = ref (left ? ref _leftChokeTarget : ref _rightChokeTarget);
		ref PhysicsJoint weld = ref (left ? ref _leftWeld : ref _rightWeld);
		var hand = GetBonePhysicsBody( left ? "hand_L" : "hand_R" );
		var forearm = GetBonePhysicsBody( left ? "arm_lower_L" : "arm_lower_R" );
		var shoulderPb = GetBonePhysicsBody( left ? "arm_upper_L" : "arm_upper_R" );

		if ( !wantGrab || hand is null || !IsFinite( hand.MassCenter ) )
		{
			if ( grabbing ) BreakHandGrab( left );
			return;
		}

		if ( !grabbing )
		{
			if ( now < cd ) return;

			// Exact ±6 hull Use & weapon pickup BEFORE welding — return cleanly on pickup/door toggle
			// so toggling a ZDoor NEVER welds your hand onto the swinging door Leaf! (#431 #9, #442 #6)
			if ( !chokeCand.IsValid() )
			{
				var useTr = Scene.Trace.Box( new BBox( new Vector3( -6f ), new Vector3( 6f ) ), hand.MassCenter, hand.MassCenter )
					.IgnoreGameObjectHierarchy( RagdollObject )
					.WithoutTags( "player", "effect", "trigger", "world", "noclip", "sky" ).Run();
				if ( useTr.Hit )
				{
					var pickup = useTr.GameObject?.GetComponentInParent<ZWorldPickup>();
					if ( pickup.IsValid() && pickup.TryPickup( ply ) )
					{
						cd = now + 0.30f;
						return;
					}
					if ( now >= _nextHandDoorUse )
					{
						var door = useTr.GameObject?.GetComponentInParent<ZDoor>();
						if ( door.IsValid() )
						{
							door.Toggle( ply );
							_nextHandDoorUse = now + 0.45f;
							cd = now + 0.40f;
							return;
						}
					}
				}
			}

			SceneTraceResult hit = default;
			bool found = false;
			bool isChoke = false;
			if ( chokeCand.IsValid() && chokeHead is not null && IsFinite( chokeHead.MassCenter ) )
			{
				// Guard choking range & LOS so hands can't teleport through walls onto a distant ragdoll
				Vector3 shPos = (shoulderPb is not null && IsFinite( shoulderPb.Position )) ? shoulderPb.Position : hand.MassCenter;
				if ( shPos.Distance( chokeHead.MassCenter ) <= 28f )
				{
					var losTr = Scene.Trace.Ray( shPos, chokeHead.MassCenter )
						.IgnoreGameObjectHierarchy( RagdollObject )
						.IgnoreGameObjectHierarchy( chokeCand.RagdollObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "weapon", "noclip" ).Run();
					if ( !losTr.Hit )
					{
						found = true;
						isChoke = true;
					}
				}
			}
			if ( !found )
			{
				float bestDist = 7.8f;
				Vector3 backStart = (forearm is not null && IsFinite( forearm.MassCenter ))
					? Vector3.Lerp( hand.MassCenter, forearm.MassCenter, 0.45f )
					: hand.MassCenter;

				void ConsiderProbe( Vector3 endPos, float radius )
				{
					SceneTraceResult tr = radius > 0f
						? Scene.Trace.Sphere( radius, hand.MassCenter, endPos )
							.IgnoreGameObjectHierarchy( RagdollObject )
							.WithoutTags( "player", "effect", "trigger", "pickup", "weapon", "noclip", "sky" ).Run()
						: Scene.Trace.Ray( hand.MassCenter, endPos )
							.IgnoreGameObjectHierarchy( RagdollObject )
							.WithoutTags( "player", "effect", "trigger", "pickup", "weapon", "noclip", "sky" ).Run();

					// StartedSolid back-off: trace from forearm toward palm end so we always get the true exterior surface & outward normal!
					if ( tr.StartedSolid && backStart.DistanceSquared( hand.MassCenter ) > 0.25f )
					{
						tr = radius > 0f
							? Scene.Trace.Sphere( MathF.Min( radius, 2.0f ), backStart, endPos )
								.IgnoreGameObjectHierarchy( RagdollObject )
								.WithoutTags( "player", "effect", "trigger", "pickup", "weapon", "noclip", "sky" ).Run()
							: Scene.Trace.Ray( backStart, endPos )
								.IgnoreGameObjectHierarchy( RagdollObject )
								.WithoutTags( "player", "effect", "trigger", "pickup", "weapon", "noclip", "sky" ).Run();
					}

					if ( !tr.Hit || tr.StartedSolid || !IsFinite( tr.HitPosition ) || !IsFinite( tr.Normal ) || tr.Normal.LengthSquared < 0.25f )
						return;
					float d = tr.HitPosition.Distance( hand.MassCenter );
					if ( d < bestDist )
					{
						bestDist = d;
						hit = tr;
						found = true;
					}
				}

				// Tight palm-contact probes across look-forward, hand-forward, 3-ray palm fan, and floor — pick CLOSEST hit!
				if ( IsFinite( eyeRot ) )
					ConsiderProbe( hand.MassCenter + eyeRot.Forward * 5.5f, 2.8f );
				if ( IsFinite( hand.Rotation ) )
				{
					ConsiderProbe( hand.MassCenter + hand.Rotation.Forward * 5.0f, 2.5f );
					var palmAxis = IsValveRagdoll ? hand.Rotation.Right : hand.Rotation.Forward;
					for ( int i = 1; i <= 3; i++ )
						ConsiderProbe( hand.MassCenter + palmAxis * 6.5f + hand.Rotation.Up * ((i - 2) * 3f), 0f );
				}
				ConsiderProbe( hand.MassCenter + Vector3.Down * 6.0f, 3.2f );
			}
			if ( !found ) return;

			ZDoor hitDoor = isChoke ? null : hit.GameObject?.GetComponentInParent<ZDoor>();
			if ( hitDoor.IsValid() && hitDoor.IsBroken ) return;

			bool isKeyframed = !isChoke && hit.Body is not null && hit.Body.BodyType == PhysicsBodyType.Keyframed;
			bool isWorld = !isChoke && !isKeyframed && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static || hit.Body == Scene.PhysicsWorld?.Body);
			// Always anchor static world grabs to Scene.PhysicsWorld.Body (identity transform: eliminates rotated/scaled collider bugs!)
			PhysicsBody anchorBody = isChoke
				? chokeHead
				: (isWorld ? Scene.PhysicsWorld?.Body : hit.Body);
			if ( anchorBody is null || anchorBody == hand ) return;

			Vector3 hitNormal = isChoke ? Vector3.Up : hit.Normal.Normal;
			Vector3 safeCenter = hand.MassCenter;
			if ( isChoke )
			{
				Vector3 deltaChoke = ClampLen( chokeHead.MassCenter - hand.MassCenter, 12f );
				hand.Position += deltaChoke;
				if ( IsFinite( chokeHead.Velocity ) )
					hand.Velocity = ClampLen( chokeHead.Velocity, 400f );
				hand.AngularVelocity *= 0.1f;
				safeCenter = hand.MassCenter;
				point = safeCenter;
				chokeRef = chokeCand;
			}
			else
			{
				// Guarantee hand MassCenter sits >= 2.2 HU outside the hit plane along hitNormal (zero penetration solver war,
				// zero rigid lever arm!) using a corner-safe sphere trace and forearm distance cap!
				float distToPlane = Vector3.Dot( hand.MassCenter - hit.HitPosition, hitNormal );
				if ( distToPlane < 2.2f )
				{
					float pushOut = MathF.Min( 2.2f - distToPlane, 2.5f );
					Vector3 wantCenter = hand.MassCenter + hitNormal * pushOut;
					var clrTr = Scene.Trace.Sphere( 1.8f, hand.MassCenter, wantCenter )
						.IgnoreGameObjectHierarchy( RagdollObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "weapon", "noclip" ).Run();
					if ( !clrTr.Hit && (forearm is null || !IsFinite( forearm.MassCenter ) || forearm.MassCenter.Distance( wantCenter ) <= 13.5f) )
					{
						hand.Position += (wantCenter - hand.MassCenter);
						safeCenter = wantCenter;
					}
				}
				// Zero / match hand velocity on attach so fast reach momentum never turns into an orbital wall whip!
				hand.Velocity = (isWorld || isKeyframed) ? Vector3.Zero : (IsFinite( anchorBody.Velocity ) ? ClampLen( anchorBody.Velocity, 400f ) : Vector3.Zero);
				hand.AngularVelocity *= 0.1f;
				point = safeCenter;
				chokeRef = null;
			}

			try
			{
				// Pivoting BallSocket joint anchored at hand.MassCenter (0.00 HU lever arm) with Collisions=true for walls & props!
				// (Uses 2-arg PhysicsPoint.World overload — 3-arg CreateBallSocket has a Point2.LocalPosition sign-flip bug in s&box 26.12.)
				var bs = PhysicsJoint.CreateBallSocket(
					PhysicsPoint.World( hand, safeCenter ),
					PhysicsPoint.World( anchorBody, safeCenter ) );
				if ( bs is null ) return;
				// CRITICAL: keep Collisions = true on world/prop/crate grabs (matches sv_control.lua:627 nocollide=false!)
				// so hands NEVER sink inside walls, doorways, or crates while forearms collide outside!
				bs.Collisions = !isChoke;
				bs.Friction = isWorld ? 0.22f : 0.25f;
				bs.Strength = isWorld ? (WorldWeldStrength * 2f) : 0f;
				bool isLeftCapture = left;
				bs.OnBreak += () => BreakHandGrab( isLeftCapture );
				weld = bs;
			}
			catch { return; }

			if ( left ) IsGrabbingLeft = true; else IsGrabbingRight = true;
			cd = now + 0.35f;
			// Exact sv_control.lua:621, 709: 1.5 - trace.HitNormal.z (air/choke normal.z == 0 -> 1.5)
			stamMod = isChoke ? 1.5f : Math.Clamp( 1.5f - hitNormal.z, 0.5f, 2.5f );
			grabNormal = hitNormal;
			grabIsWorld = isWorld;
			grabIsKeyframed = isKeyframed;
			grabDoor = hitDoor;
			grabDoorRot = hitDoor.IsValid() ? hitDoor.WorldRotation : Rotation.Identity;
			targetBody = isWorld ? null : anchorBody;
			targetObj = isWorld ? null : (isChoke ? chokeCand.RagdollObject : hit.GameObject);
			grabLocalAnchor = !isWorld ? anchorBody.Transform.PointToLocal( safeCenter ) : Vector3.Zero;
			BroadcastRagdollSfxRpc( 5, safeCenter, left ? 0.5f : 0.55f, Game.Random.Float( 0.95f, 1.05f ) );
		}
		else
		{
			if ( weld is null ) { BreakHandGrab( left ); return; }
			if ( chokeRef is not null && (!chokeRef.IsValid() || !chokeRef.IsFaked || !chokeRef.RagdollObject.IsValid()) )
			{
				BreakHandGrab( left );
				return;
			}
			if ( !grabIsWorld && !targetObj.IsValid() )
			{
				BreakHandGrab( left );
				return;
			}
			// Auto-release immediately if a grabbed ZDoor starts swinging (>2 deg) or breaks so it never crushes us into the jamb!
			if ( grabDoor.IsValid() && (grabDoor.IsBroken || grabDoor.WorldRotation.Distance( grabDoorRot ) > 2f) )
			{
				BreakHandGrab( left );
				return;
			}
			if ( grabIsWorld && hand.MassCenter.DistanceSquared( point ) > 11.5f * 11.5f )
			{
				BreakHandGrab( left );
				return;
			}
			try
			{
				if ( weld.Body1 is null || weld.Body2 is null ) { BreakHandGrab( left ); return; }
				if ( !grabIsWorld && targetBody is not null )
				{
					var liveAnchor = targetBody.Transform.PointToWorld( grabLocalAnchor );
					if ( IsFinite( liveAnchor ) )
					{
						point = liveAnchor;
						float maxStretch = chokeRef is not null ? 14f : 12f;
						if ( hand.MassCenter.DistanceSquared( liveAnchor ) > maxStretch * maxStretch )
						{
							BreakHandGrab( left );
							return;
						}
					}
				}
			}
			catch
			{
				BreakHandGrab( left );
				return;
			}

			// Exact sv_control.lua:578-584, 667-673: Furry hand-grab assimilation on non-furry ragdoll
			if ( !grabIsWorld && ply.PlayerClass == ZPlayerClassId.Furry && targetObj.IsValid() )
			{
				var targetBridge = targetObj.GetComponentInParent<ZRagdollBridge>();
				var targetPly = targetBridge.IsValid() ? targetBridge.OwnerPlayer : null;
				if ( targetPly.IsValid() && targetPly != ply && targetPly.PlayerClass != ZPlayerClassId.Furry
					&& targetPly.Organism is { Alive: true } targetOrg )
				{
					targetOrg.Assimilated = MathF.Min( 1f, targetOrg.Assimilated + dt / 6f );
					targetOrg.LightStunUntil = MathF.Max( targetOrg.LightStunUntil, now + 1f );
				}
			}
		}
	}

	private void ReleaseGrabs()
	{
		if ( Networking.IsHost ) IsGrabbingLeft = IsGrabbingRight = false;
		_leftGrabBody = _rightGrabBody = null;
		_leftGrabObj = _rightGrabObj = null;
		_leftGrabIsWorld = _rightGrabIsWorld = false;
		_leftGrabIsKeyframed = _rightGrabIsKeyframed = false;
		_leftGrabNormal = _rightGrabNormal = Vector3.Up;
		_leftGrabLocalAnchor = _rightGrabLocalAnchor = Vector3.Zero;
		_leftGrabDoor = _rightGrabDoor = null;
		_leftChokeTarget = _rightChokeTarget = _chokingTarget = null;
		_playedChokeSfx = false;
		_notifiedChokeOtrub = false;
		RemoveJoint( ref _leftWeld );
		RemoveJoint( ref _rightWeld );
	}

	private static void RemoveJoint( ref PhysicsJoint joint )
	{
		if ( joint is null ) return;
		try { joint.Remove(); } catch { }
		joint = null;
	}

	private void ApplyTowardImpulse( string boneName, Vector3 targetPos, float strength, float jitter )
	{
		var pb = GetBonePhysicsBody( boneName );
		if ( pb is null ) return;
		var dir = (targetPos - pb.MassCenter).Normal;
		var imp = (dir * strength + ZMath.VectorRand( -jitter, jitter )) * VPhysImpulseScale;
		if ( IsFinite( imp ) ) { pb.Sleeping = false; pb.ApplyImpulse( ClampLen( imp, 1200f ) ); }
	}

	/// <summary>
	/// Computes anatomically aligned, zero-wrist-twist world rotations for UpperArm, Forearm, and Hand from the
	/// model's exact ValveBiped bind pose (+X=fingers, -Y=palm, +Z=L_Thumb / -Z=R_Thumb; L_Hand +90 deg / R_Hand -90 deg
	/// roll relative to Forearm), eliminating wrist knotting and palm-up inversions across all camera pitch angles.
	/// </summary>
	private static void ComputeReachArmRotations(
		Model mdl,
		bool isValve,
		bool isLeft,
		Vector3 reachDir,
		Vector3 camUp,
		float palmDownWeight,
		float palmInwardWeight,
		out Rotation upperRot,
		out Rotation foreRot,
		out Rotation handRot )
	{
		Vector3 fwd = (IsFinite( reachDir ) && reachDir.LengthSquared > 1e-6f) ? reachDir.Normal : Vector3.Forward;
		Vector3 rawUp = (IsFinite( camUp ) && camUp.LengthSquared > 1e-6f) ? camUp.Normal : Vector3.Up;
		Vector3 upOrtho = rawUp - fwd * Vector3.Dot( rawUp, fwd );
		if ( upOrtho.LengthSquared < 1e-4f )
		{
			var fb = MathF.Abs( fwd.z ) < 0.9f ? Vector3.Up : Vector3.Forward;
			upOrtho = fb - fwd * Vector3.Dot( fb, fwd );
		}
		upOrtho = upOrtho.LengthSquared > 1e-6f ? upOrtho.Normal : Vector3.Up;

		if ( !isValve )
		{
			handRot = Rotation.LookAt( fwd, upOrtho ).Normal;
			foreRot = handRot;
			upperRot = handRot;
			return;
		}

		// Right-handed basis around reachDir: fwd x leftOrtho = upOrtho
		Vector3 leftOrtho = Vector3.Cross( upOrtho, fwd );
		leftOrtho = leftOrtho.LengthSquared > 1e-6f ? leftOrtho.Normal : Vector3.Left;
		Vector3 inward = isLeft ? -leftOrtho : leftOrtho;

		Vector3 wantPalm = -upOrtho * palmDownWeight + inward * palmInwardWeight;
		wantPalm = wantPalm.LengthSquared > 1e-6f ? wantPalm.Normal : -upOrtho;

		// ValveBiped L_Hand & R_Hand: +X = fingers (fwd), -Y = palm (wantPalm) => +Y = knuckles (-wantPalm), +Z = fwd x (+Y)
		Vector3 handZ = Vector3.Cross( fwd, -wantPalm );
		handZ = handZ.LengthSquared > 1e-6f ? handZ.Normal : (isLeft ? inward : -inward);
		handRot = Rotation.LookAt( fwd, handZ ).Normal;

		// Derive zero-twist Forearm & UpperArm rotations from bind pose, then remove ValveBiped's ~20 deg
		// bind-pose elbow bend by aligning each segment's true bone-length axis collinearly along fwd (0 deg straight arm!)
		string side = isLeft ? "L" : "R";
		var bUpper = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_UpperArm" );
		var bFore = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Forearm" );
		var bHand = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Hand" );

		if ( bFore is not null && bHand is not null && IsFinite( bFore.LocalTransform.Rotation ) && IsFinite( bHand.LocalTransform.Rotation ) )
		{
			var bindForeToHand = (bFore.LocalTransform.Rotation.Inverse * bHand.LocalTransform.Rotation).Normal;
			var foreRot0 = (handRot * bindForeToHand.Inverse).Normal;
			var bindForeSeg = bHand.LocalTransform.Position - bFore.LocalTransform.Position;
			if ( bindForeSeg.LengthSquared > 0.25f )
			{
				var foreAxisLocal = (bFore.LocalTransform.Rotation.Inverse * bindForeSeg.Normal).Normal;
				var curForeAxis = (foreRot0 * foreAxisLocal).Normal;
				foreRot = (ShortestArc( curForeAxis, fwd ) * foreRot0).Normal;
			}
			else
			{
				foreRot = foreRot0;
			}
		}
		else
		{
			foreRot = RotateAroundWorld( handRot, fwd, isLeft ? -90f : 90f ).Normal;
		}

		if ( bUpper is not null && bFore is not null && IsFinite( bUpper.LocalTransform.Rotation ) && IsFinite( bFore.LocalTransform.Rotation ) )
		{
			var bindUpperToFore = (bUpper.LocalTransform.Rotation.Inverse * bFore.LocalTransform.Rotation).Normal;
			var upperRot0 = (foreRot * bindUpperToFore.Inverse).Normal;
			var bindUpperSeg = bFore.LocalTransform.Position - bUpper.LocalTransform.Position;
			if ( bindUpperSeg.LengthSquared > 0.25f )
			{
				var upperAxisLocal = (bUpper.LocalTransform.Rotation.Inverse * bindUpperSeg.Normal).Normal;
				var curUpperAxis = (upperRot0 * upperAxisLocal).Normal;
				upperRot = (ShortestArc( curUpperAxis, fwd ) * upperRot0).Normal;
			}
			else
			{
				upperRot = upperRot0;
			}
		}
		else
		{
			upperRot = foreRot;
		}
	}

	private static Rotation ShortestArc( Vector3 from, Vector3 to )
	{
		if ( from.LengthSquared < 1e-8f || to.LengthSquared < 1e-8f ) return Rotation.Identity;
		var a = from.Normal;
		var b = to.Normal;
		float dot = Math.Clamp( Vector3.Dot( a, b ), -1f, 1f );
		if ( dot > 0.9999f ) return Rotation.Identity;
		if ( dot < -0.9999f )
		{
			var ortho = MathF.Abs( a.z ) < 0.9f ? Vector3.Cross( a, Vector3.Up ) : Vector3.Cross( a, Vector3.Forward );
			return ortho.LengthSquared > 1e-6f ? Rotation.FromAxis( ortho.Normal, 180f ) : Rotation.Identity;
		}
		var axis = Vector3.Cross( a, b );
		if ( axis.LengthSquared < 1e-8f ) return Rotation.Identity;
		float deg = MathX.RadianToDegree( MathF.Acos( dot ) );
		return Rotation.FromAxis( axis.Normal, deg );
	}

	/// <summary>
	/// Computes exact world bone rotation for a desired character facing orientation using the model's true
	/// standing bind rotation (bone.LocalTransform.Rotation), eliminating hardcoded axis guesses across ValveBiped/custom models.
	/// </summary>
	private static Rotation ComputeBoneWorldTargetRotation( Model mdl, string boneName, Rotation desiredFacingRot, bool isSpineFallback )
	{
		if ( !IsFinite( desiredFacingRot ) ) desiredFacingRot = Rotation.Identity;
		var bone = ZBoneUtil.GetBone( mdl, boneName );
		if ( bone is not null && IsFinite( bone.LocalTransform.Rotation ) )
			return (desiredFacingRot * bone.LocalTransform.Rotation).Normal;
		var r = RotateAroundWorld( desiredFacingRot, desiredFacingRot.Forward, 90f );
		r = RotateAroundWorld( r, r.Up, 90f );
		if ( isSpineFallback )
			r = RotateAroundWorld( r, r.Forward, 180f );
		return r.Normal;
	}

	private static void ApplyCounterLinearImpulse( Vector3 appliedLinImp, PhysicsBody counterBody, PhysicsBody counterBody2, PhysicsBody sourceBody )
	{
		if ( !IsFinite( appliedLinImp ) || appliedLinImp.LengthSquared < 1e-4f ) return;
		bool c1 = counterBody is not null && counterBody != sourceBody && float.IsFinite( counterBody.Mass ) && counterBody.Mass > 0.01f;
		bool c2 = counterBody2 is not null && counterBody2 != sourceBody && counterBody2 != counterBody && float.IsFinite( counterBody2.Mass ) && counterBody2.Mass > 0.01f;
		if ( c1 && c2 )
		{
			if ( appliedLinImp.LengthSquared > 1f ) { counterBody.Sleeping = false; counterBody2.Sleeping = false; }
			counterBody.ApplyImpulse( -appliedLinImp * 0.65f );
			counterBody2.ApplyImpulse( -appliedLinImp * 0.35f );
		}
		else if ( c1 )
		{
			if ( appliedLinImp.LengthSquared > 1f ) counterBody.Sleeping = false;
			counterBody.ApplyImpulse( -appliedLinImp );
		}
		else if ( c2 )
		{
			if ( appliedLinImp.LengthSquared > 1f ) counterBody2.Sleeping = false;
			counterBody2.ApplyImpulse( -appliedLinImp );
		}
	}

	/// <summary>
	/// Critically-damped Rubikon velocity-error servo (replaces energy-injecting rawDv/rawDw and dt/t double-division).
	/// Optional counterBody/counterBody2 enforce exact Newton's 3rd Law (sum of internal impulses == 0) so
	/// internal limb motion NEVER creates tractor-beam floor drift while preserving crisp, zero-thrash tracking.
	/// Strictly clamped &amp; NaN-guarded.
	/// </summary>
	public static void ApplyShadowControl(
		PhysicsBody pb,
		Vector3? targetPos,
		Rotation? targetRot,
		float secondsToArrive,
		float maxAngularDeg,
		float maxAngularDampDeg,
		float maxSpeed,
		float maxSpeedDamp,
		float dampFactor,
		float power,
		float dt,
		PhysicsBody counterBody = null,
		PhysicsBody counterBody2 = null )
	{
		if ( pb is null || !float.IsFinite( pb.Mass ) || pb.Mass <= 0.001f || !float.IsFinite( dt ) || dt <= 0.0001f ) return;
		if ( !IsFinite( pb.MassCenter ) || !IsFinite( pb.Velocity ) || !IsFinite( pb.AngularVelocity ) || !IsFinite( pb.Rotation ) ) return;
		float damp = Math.Clamp( dampFactor, 0f, 1f );
		float pwr = Math.Clamp( float.IsFinite( power ) ? power : 0f, 0f, 1.5f );
		if ( pwr <= 0.001f ) return;
		bool woke = false;

		if ( targetPos.HasValue && float.IsFinite( maxSpeed ) && maxSpeed > 0.001f && IsFinite( targetPos.Value ) )
		{
			float tLin = MathF.Max( secondsToArrive, dt * 1.5f );
			var delta = targetPos.Value - pb.MassCenter;
			float limSpd = maxSpeed * pwr;
			Vector3 desiredVel = ClampLen( delta / tLin, limSpd );
			Vector3 refVel = (counterBody is not null && counterBody != pb && IsFinite( counterBody.Velocity ))
				? counterBody.Velocity
				: Vector3.Zero;
			float gainLin = Math.Clamp( (dt / tLin) * (0.48f + 0.45f * damp) * ShadowLinearScale, 0.14f, 0.85f );
			Vector3 velErr = (desiredVel + refVel) - pb.Velocity;
			float maxStepDv = MathF.Max( limSpd * gainLin, 22f );
			if ( float.IsFinite( maxSpeedDamp ) && maxSpeedDamp > 0.001f )
				maxStepDv = MathF.Max( maxStepDv, maxSpeedDamp * damp );
			Vector3 dv = ClampLen( velErr * gainLin, MathF.Min( maxStepDv, 320f ) );
			if ( dv.LengthSquared > 1e-4f && IsFinite( dv ) )
			{
				Vector3 linImp = ClampLen( dv * pb.Mass, 3400f );
				if ( linImp.LengthSquared > 1e-4f && IsFinite( linImp ) )
				{
					pb.Sleeping = false; woke = true;
					pb.ApplyImpulse( linImp );
					ApplyCounterLinearImpulse( linImp, counterBody, counterBody2, pb );
				}
			}
		}

		if ( targetRot.HasValue && float.IsFinite( maxAngularDeg ) && maxAngularDeg > 0.001f && IsFinite( targetRot.Value ) )
		{
			Rotation q = targetRot.Value * pb.Rotation.Inverse;
			if ( !IsFinite( q ) ) return;
			if ( q.w < 0f ) q = new Rotation( -q.x, -q.y, -q.z, -q.w );
			float sinHalf = MathF.Sqrt( q.x * q.x + q.y * q.y + q.z * q.z );
			float angleRad = sinHalf > 1e-5f ? 2f * MathF.Atan2( sinHalf, Math.Clamp( q.w, -1f, 1f ) ) : 0f;
			Vector3 axis = sinHalf > 1e-5f ? new Vector3( q.x, q.y, q.z ) / sinHalf : Vector3.Up;

			float tAng = MathF.Max( secondsToArrive, dt * 1.5f );
			float maxAngRad = maxAngularDeg.DegreeToRadian() * pwr;
			Vector3 desiredOmega = ClampLen( axis * (angleRad / tAng), maxAngRad );
			float dampEff = (float.IsFinite( maxAngularDampDeg ) && maxAngularDampDeg > 0.001f) ? damp : MathF.Min( damp, 0.35f );
			// Critically-damped discrete velocity-error gain (NO dt/t double-division!)
			float angGain = Math.Clamp( (0.38f + 0.48f * dampEff) * ShadowAngularScale, 0.28f, 0.85f );
			Vector3 dOmega = ClampLen( (desiredOmega - pb.AngularVelocity) * angGain, MathF.Min( maxAngRad + 5f, 20f ) );

			if ( dOmega.LengthSquared > 1e-6f && IsFinite( dOmega ) )
			{
				if ( !woke ) pb.Sleeping = false;
				var inertia = pb.Inertia;
				Vector3 angImp;
				if ( inertia.LengthSquared > 1e-6f && IsFinite( inertia ) && IsFinite( pb.InertiaRotation ) )
				{
					var ri = pb.Rotation * pb.InertiaRotation;
					var localDw = ri.Inverse * dOmega;
					angImp = ri * (localDw * inertia);
				}
				else
				{
					angImp = dOmega * (pb.Mass * 12f);
				}
				if ( IsFinite( angImp ) )
					pb.ApplyAngularImpulse( ClampLen( angImp, Math.Clamp( pb.Mass * 1450f, 900f, 38000f ) ) );
			}
		}
	}

	/// <summary>
	/// Applies exact Z-City hg.IdealMassPlayer masses (supporting both ValveBiped.Bip01_* and ValveBiped_Bip01_*
	/// bundled bone names) with the sv_tier_0.lua:199 4 kg fallback so Rubikon bodies never inherit heavy raw capsule volume masses.
	/// </summary>
	internal static void ApplyIdealValveRagdollMasses( ModelPhysics mp )
	{
		if ( !mp.IsValid() || mp.Model is null ) return;
		ZValveBipedRetarget.ApplyValveIdealMasses( mp );
		foreach ( var part in mp.Bodies )
		{
			if ( part.Component.IsValid() && part.Component.MassOverride <= 0.001f )
				part.Component.MassOverride = 4f;
		}
	}

	/// <summary>
	/// Initializes all ModelPhysics bodies on a freshly spawned FakeRagdoll or ZCorpse with sanitized
	/// unit scales, finite non-overlapping positions, DragDisabler damping (0.2), clamped velocities,
	/// and zeroed angular velocity (unless inheriting exact live FakeRagdoll angular velocity).
	/// </summary>
	internal static void InitializeRagdollBodies(
		ModelPhysics mp,
		SkinnedModelRenderer smr,
		GameObject rootGo,
		Vector3 initVel,
		Dictionary<int, (Vector3 Pos, Rotation Rot, Vector3 Vel, Vector3 AngVel)> fakeBones,
		bool isValve,
		Rotation? overrideHeadRot )
	{
		if ( !mp.IsValid() || !rootGo.IsValid() ) return;
		var mdl = mp.Model ?? smr?.Model;
		var safeVel = ClampLen( initVel, 1800f );
		var rootPos = IsFinite( rootGo.WorldPosition ) ? rootGo.WorldPosition : Vector3.Zero;
		var rootRot = IsFinite( rootGo.WorldRotation ) ? rootGo.WorldRotation.Normal : Rotation.Identity;
		var rootTx = new Transform( rootPos, rootRot, 1f );

		int pelvisIdx = ZBoneUtil.GetBone( mdl, isValve ? "ValveBiped.Bip01_Pelvis" : "pelvis" )?.Index ?? -1;
		int spine4Idx = ZBoneUtil.GetBone( mdl, isValve ? "ValveBiped.Bip01_Spine4" : "spine_2" )?.Index ?? -1;
		int headIdx = ZBoneUtil.GetBone( mdl, isValve ? "ValveBiped.Bip01_Head1" : "head" )?.Index ?? -1;

		// Determine clean pelvis anchor
		Vector3 pelvisPos = rootPos + Vector3.Up * 36f;
		if ( fakeBones is not null && pelvisIdx >= 0 && fakeBones.TryGetValue( pelvisIdx, out var fPel ) && IsFinite( fPel.Pos ) )
		{
			pelvisPos = fPel.Pos;
		}
		else
		{
			foreach ( var part in mp.Bodies )
			{
				if ( part.Bone != pelvisIdx || !part.Component.IsValid() || part.Component.PhysicsBody is not { } pb ) continue;
				if ( IsFinite( pb.Position ) && pb.Position.DistanceSquared( pelvisPos ) < 64f * 64f )
					pelvisPos = pb.Position;
				break;
			}
		}

		// Locate Spine4 so we can separate any 1P-collapsed Head1 that spawned inside Spine4
		bool hasSpine4 = false;
		Vector3 spine4Pos = pelvisPos + Vector3.Up * 16f;
		Rotation spine4Rot = rootRot;
		if ( spine4Idx >= 0 )
		{
			if ( fakeBones is not null && fakeBones.TryGetValue( spine4Idx, out var fSp ) && IsFinite( fSp.Pos ) && fSp.Pos.DistanceSquared( pelvisPos ) <= 48f * 48f )
			{
				spine4Pos = fSp.Pos;
				spine4Rot = IsFinite( fSp.Rot ) ? fSp.Rot.Normal : rootRot;
				hasSpine4 = true;
			}
			else
			{
				foreach ( var part in mp.Bodies )
				{
					if ( part.Bone != spine4Idx || !part.Component.IsValid() || part.Component.PhysicsBody is not { } pb ) continue;
					if ( IsFinite( pb.Position ) && pb.Position.DistanceSquared( pelvisPos ) <= 48f * 48f )
					{
						spine4Pos = pb.Position;
						spine4Rot = IsFinite( pb.Rotation ) ? pb.Rotation.Normal : rootRot;
						hasSpine4 = true;
					}
					break;
				}
			}
		}

		// Build index -> Bone lookup for safe model-bind fallback if CopyBonesFrom returned an outlier
		Dictionary<int, BoneCollection.Bone> boneMap = null;
		if ( mdl is not null )
		{
			boneMap = new Dictionary<int, BoneCollection.Bone>();
			foreach ( var b in mdl.Bones.AllBones ) boneMap[b.Index] = b;
		}

		foreach ( var part in mp.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			part.Component.GameObject.WorldScale = Vector3.One;
			part.Component.Tags.Add( "ragdoll" );
			part.Component.Tags.Add( "ragdoll_pass" );

			var pb = part.Component.PhysicsBody;
			if ( pb is null ) { part.Component.Velocity = safeVel; continue; }

			// Raise collider & shape friction + modest damping so ragdolls grip concrete instead of ice-skating
			foreach ( var col in part.Component.GameObject.GetComponents<Collider>() )
				if ( col.IsValid() ) col.Friction = RagdollColliderFriction;
			foreach ( var sh in pb.Shapes )
				if ( sh is not null ) sh.Friction = RagdollColliderFriction;

			pb.LinearDamping = 0.18f;
			pb.AngularDamping = 0.20f;

			Vector3 targetPos;
			Rotation targetRot;
			Vector3 targetVel;
			Vector3 targetAngVel;

			if ( fakeBones is not null && fakeBones.TryGetValue( part.Bone, out var fb )
				&& IsFinite( fb.Pos ) && fb.Pos.DistanceSquared( pelvisPos ) <= 56f * 56f )
			{
				targetPos = fb.Pos;
				targetRot = IsFinite( fb.Rot ) ? fb.Rot.Normal : rootRot;
				targetVel = ClampLen( fb.Vel, 1800f );
				targetAngVel = ClampLen( fb.AngVel, 30f );
			}
			else
			{
				bool posOk = IsFinite( pb.Position ) && pb.Position.DistanceSquared( pelvisPos ) <= 56f * 56f
					&& !(pb.Position.LengthSquared < 1f && pelvisPos.LengthSquared > 100f);
				if ( posOk )
				{
					targetPos = pb.Position;
				}
				else if ( boneMap is not null && boneMap.TryGetValue( part.Bone, out var mb ) )
				{
					var bindWorld = rootTx.ToWorld( mb.LocalTransform.WithScale( 1f ) );
					targetPos = (IsFinite( bindWorld.Position ) && bindWorld.Position.DistanceSquared( pelvisPos ) <= 52f * 52f)
						? bindWorld.Position
						: pelvisPos + Vector3.Up * 4f;
				}
				else
				{
					targetPos = pelvisPos + Vector3.Up * 4f;
				}
				targetRot = IsFinite( pb.Rotation ) ? pb.Rotation.Normal : rootRot;
				targetVel = safeVel;
				targetAngVel = Vector3.Zero;
			}

			// Prevent 1P-collapsed Head1 from spawning interpenetrating Spine4 (which detonates Rubikon neck joints)
			if ( fakeBones is null && part.Bone == headIdx && hasSpine4 && targetPos.DistanceSquared( spine4Pos ) < 3.0f * 3.0f )
				targetPos = spine4Pos + (isValve ? spine4Rot.Forward : Vector3.Up) * 6.0f;

			if ( overrideHeadRot.HasValue && part.Bone == headIdx && IsFinite( overrideHeadRot.Value ) )
				targetRot = overrideHeadRot.Value.Normal;

			part.Component.WorldPosition = targetPos;
			part.Component.WorldRotation = targetRot;
			pb.Position = targetPos;
			pb.Rotation = targetRot;
			pb.Velocity = targetVel;
			pb.AngularVelocity = targetAngVel;
			part.Component.Velocity = targetVel;
			pb.Sleeping = false;
		}
	}

	internal static bool GuardCrazyPhysics( ModelPhysics mp )
	{
		if ( !mp.IsValid() ) return false;
		bool snappedAny = false;
		const float MaxWorldDistSq = 100000f * 100000f;
		const float MaxBoneFromPelvisSq = 62f * 62f; // Anatomical human ragdoll max radius is ~45 HU; >62 HU = dislocated spike!
		const float MaxLinearSpd = 2800f;
		const float MaxAngSpd = 45f;

		var mdl = mp.Model;
		int pelvisIdx = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Pelvis" )?.Index
			?? ZBoneUtil.GetBone( mdl, "pelvis" )?.Index
			?? ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Spine2" )?.Index
			?? ZBoneUtil.GetBone( mdl, "spine_1" )?.Index
			?? -1;

		// Pick a reliable torso anchor: prefer pelvis if coherent with at least 1 other body, else centroid of largest cluster
		Vector3 anchorPos = IsFinite( mp.WorldPosition ) ? mp.WorldPosition + Vector3.Up * 16f : Vector3.Up * 32f;
		Rotation anchorRot = IsFinite( mp.WorldRotation ) ? mp.WorldRotation.Normal : Rotation.Identity;
		PhysicsBody pelvisPb = null;
		int finiteCount = 0;
		foreach ( var part in mp.Bodies )
		{
			var pb = part.Component.IsValid() ? part.Component.PhysicsBody : null;
			if ( pb is null || !IsFinite( pb.Position ) || pb.Position.LengthSquared > MaxWorldDistSq ) continue;
			finiteCount++;
			if ( part.Bone == pelvisIdx ) pelvisPb = pb;
		}

		bool pelvisCoherent = false;
		if ( pelvisPb is not null )
		{
			int near = 0;
			foreach ( var part in mp.Bodies )
			{
				var pb = part.Component.IsValid() ? part.Component.PhysicsBody : null;
				if ( pb is null || pb == pelvisPb || !IsFinite( pb.Position ) ) continue;
				if ( pb.Position.DistanceSquared( pelvisPb.Position ) <= MaxBoneFromPelvisSq ) near++;
			}
			if ( near >= 2 || finiteCount <= 2 )
			{
				anchorPos = pelvisPb.Position;
				anchorRot = IsFinite( pelvisPb.Rotation ) ? pelvisPb.Rotation.Normal : anchorRot;
				pelvisCoherent = true;
			}
		}

		if ( !pelvisCoherent && finiteCount > 0 )
		{
			// Find the body with the most neighbors within 62 HU (guarantees a single exploded pelvis can't pull the whole ragdoll)
			int bestNeighbors = -1;
			Vector3 bestPos = anchorPos;
			Rotation bestRot = anchorRot;
			foreach ( var pA in mp.Bodies )
			{
				var pbA = pA.Component.IsValid() ? pA.Component.PhysicsBody : null;
				if ( pbA is null || !IsFinite( pbA.Position ) || pbA.Position.LengthSquared > MaxWorldDistSq ) continue;
				int n = 0;
				foreach ( var pB in mp.Bodies )
				{
					var pbB = pB.Component.IsValid() ? pB.Component.PhysicsBody : null;
					if ( pbB is null || !IsFinite( pbB.Position ) ) continue;
					if ( pbA.Position.DistanceSquared( pbB.Position ) <= MaxBoneFromPelvisSq ) n++;
				}
				if ( n > bestNeighbors )
				{
					bestNeighbors = n;
					bestPos = pbA.Position;
					bestRot = IsFinite( pbA.Rotation ) ? pbA.Rotation.Normal : anchorRot;
				}
			}
			anchorPos = bestPos;
			anchorRot = bestRot;
		}

		foreach ( var part in mp.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			var go = part.Component.GameObject;
			if ( !IsFinite( go.WorldScale ) || go.WorldScale.x < 0.95f || go.WorldScale.x > 1.05f )
				go.WorldScale = Vector3.One;

			var pb = part.Component.PhysicsBody;
			if ( pb is null ) continue;

			bool badPos = !IsFinite( pb.Position )
				|| pb.Position.LengthSquared > MaxWorldDistSq
				|| pb.Position.DistanceSquared( anchorPos ) > MaxBoneFromPelvisSq;
			if ( badPos )
			{
				// Snap dislocated/exploded bone (even if sleeping!) cleanly back onto the torso so skinning never spikes
				snappedAny = true;
				var safePos = anchorPos + Vector3.Up * 4f;
				var safeRot = IsFinite( pb.Rotation ) ? pb.Rotation.Normal : anchorRot;
				pb.Position = safePos;
				pb.Rotation = safeRot;
				pb.Velocity = Vector3.Zero;
				pb.AngularVelocity = Vector3.Zero;
				pb.Sleeping = false;
				go.WorldPosition = safePos;
				go.WorldRotation = safeRot;
				continue;
			}
			if ( !IsFinite( pb.Rotation ) )
			{
				pb.Rotation = anchorRot;
				pb.AngularVelocity = Vector3.Zero;
				go.WorldRotation = anchorRot;
			}
			if ( pb.Sleeping ) continue;

			if ( !IsFinite( pb.Velocity ) )
			{
				pb.Velocity = Vector3.Zero;
				pb.AngularVelocity = Vector3.Zero;
			}
			else if ( pb.Velocity.LengthSquared > MaxLinearSpd * MaxLinearSpd )
			{
				pb.Velocity = ClampLen( pb.Velocity, MaxLinearSpd );
			}

			if ( !IsFinite( pb.AngularVelocity ) )
				pb.AngularVelocity = Vector3.Zero;
			else if ( pb.AngularVelocity.LengthSquared > MaxAngSpd * MaxAngSpd )
				pb.AngularVelocity = ClampLen( pb.AngularVelocity, MaxAngSpd );
		}

		// Tight anatomical neck-separation guard (Spine4/Spine2 <-> Head1): makes giraffe-neck stretching impossible
		// even on broken necks, heavy headshots, or sleeping ragdolls!
		if ( mdl is not null )
		{
			int headBoneIdx = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Head1" )?.Index
				?? ZBoneUtil.GetBone( mdl, "head" )?.Index ?? -1;
			int spine4Idx = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Spine4" )?.Index
				?? ZBoneUtil.GetBone( mdl, "spine_2" )?.Index ?? -1;
			int spine2Idx = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Spine2" )?.Index
				?? ZBoneUtil.GetBone( mdl, "spine_1" )?.Index ?? -1;

			Rigidbody headRb = null, spineRb = null;
			int actualSpineIdx = -1;
			foreach ( var part in mp.Bodies )
			{
				if ( !part.Component.IsValid() ) continue;
				if ( part.Bone == headBoneIdx ) headRb = part.Component;
				else if ( part.Bone == spine4Idx ) { spineRb = part.Component; actualSpineIdx = spine4Idx; }
				else if ( spineRb is null && part.Bone == spine2Idx ) { spineRb = part.Component; actualSpineIdx = spine2Idx; }
			}

			if ( headRb.IsValid() && spineRb.IsValid()
				&& headRb.PhysicsBody is { } hPb && spineRb.PhysicsBody is { } sPb
				&& IsFinite( hPb.Position ) && IsFinite( sPb.Position ) && IsFinite( sPb.Rotation ) )
			{
				BoneCollection.Bone bHead = null, bSpine = null;
				foreach ( var b in mdl.Bones.AllBones )
				{
					if ( b.Index == headBoneIdx ) bHead = b;
					else if ( b.Index == actualSpineIdx ) bSpine = b;
				}
				var bNeck = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Neck1" ) ?? ZBoneUtil.GetBone( mdl, "neck_0" );
				var bSpine4 = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Spine4" );

				// Project live Neck1 & Spine4 from the upper-torso physics body (Spine2 on ValveBiped citizens!)
				// so Head1 is clamped tightly around the real ~3.6u Neck1 hinge & ~6.8u Spine4 socket — NEVER a 15.5u Spine2 sphere!
				var sTx = new Transform( sPb.Position, sPb.Rotation.Normal, 1f );
				Vector3 hingePos = sPb.Position;
				float bindHingeToHead = 6.5f;
				float maxHingeToHead = 8.0f;
				bool haveNeckHinge = false;

				if ( bHead is not null && bSpine is not null )
				{
					var sBind = bSpine.LocalTransform.WithScale( 1f );
					if ( bNeck is not null )
					{
						var neckRel = sBind.ToLocal( bNeck.LocalTransform.WithScale( 1f ) ).Position;
						hingePos = sTx.PointToWorld( neckRel );
						bindHingeToHead = Math.Clamp( bNeck.LocalTransform.Position.Distance( bHead.LocalTransform.Position ), 2.0f, 5.0f );
						maxHingeToHead = bindHingeToHead + 1.8f; // ~5.4u max from Neck1!
						haveNeckHinge = true;
					}
					else if ( bSpine4 is not null )
					{
						var sp4Rel = sBind.ToLocal( bSpine4.LocalTransform.WithScale( 1f ) ).Position;
						hingePos = sTx.PointToWorld( sp4Rel );
						bindHingeToHead = Math.Clamp( bSpine4.LocalTransform.Position.Distance( bHead.LocalTransform.Position ), 3.5f, 7.5f );
						maxHingeToHead = bindHingeToHead + 1.5f; // ~8.2u max from Spine4!
						haveNeckHinge = true;
					}
					else
					{
						bindHingeToHead = Math.Clamp( bSpine.LocalTransform.Position.Distance( bHead.LocalTransform.Position ), 3.5f, 8.5f );
						maxHingeToHead = bindHingeToHead + 2.0f;
					}
				}

				bool violated = false;
				var fromHinge = hPb.Position - hingePos;
				float hingeDistSq = fromHinge.LengthSquared;
				if ( hingeDistSq > maxHingeToHead * maxHingeToHead )
					violated = true;

				// Secondary Spine4 check when Spine2 is the physics body
				if ( !violated && haveNeckHinge && bSpine4 is not null && bHead is not null && bSpine is not null )
				{
					var sp4Pos = sTx.PointToWorld( bSpine.LocalTransform.WithScale( 1f ).ToLocal( bSpine4.LocalTransform.WithScale( 1f ) ).Position );
					float maxSp4Dist = Math.Clamp( bSpine4.LocalTransform.Position.Distance( bHead.LocalTransform.Position ), 3.5f, 7.5f ) + 1.6f;
					if ( hPb.Position.DistanceSquared( sp4Pos ) > maxSp4Dist * maxSp4Dist )
						violated = true;
				}

				if ( violated && IsFinite( hingePos ) )
				{
					Vector3 pulledPos;
					if ( hingeDistSq > 1e-4f )
					{
						pulledPos = hingePos + (fromHinge / MathF.Sqrt( hingeDistSq )) * bindHingeToHead;
					}
					else if ( bHead is not null && bSpine is not null )
					{
						pulledPos = sTx.PointToWorld( bSpine.LocalTransform.WithScale( 1f ).ToLocal( bHead.LocalTransform.WithScale( 1f ) ).Position );
					}
					else
					{
						pulledPos = hingePos + sPb.Rotation.Forward * bindHingeToHead;
					}
					if ( IsFinite( pulledPos ) )
					{
						snappedAny = true;
						hPb.Position = pulledPos;
						headRb.WorldPosition = pulledPos;
						hPb.Velocity = IsFinite( sPb.Velocity ) ? sPb.Velocity : Vector3.Zero;
						hPb.AngularVelocity = Vector3.Zero;
						hPb.Sleeping = false;
					}
				}
			}
		}
		return snappedAny;
	}

}

public sealed partial class ZRagdollBridge
{
	private void Server_OnDamage( in DamageInfo damage )
	{
		var owner = OwnerPlayer;
		if ( !Networking.IsHost || !owner.IsValid() || !owner.Organism.IsValid() ) return;
		var bone = damage.Hitbox?.Bone?.Name ?? "spine_2";
		ZMath.BoneToHitGroupName( bone, out var hg );
		var rawImp = damage.Impulse ?? Vector3.Zero;
		var safeImp = ZFakeRagdoll.IsFinite( rawImp ) ? ZFakeRagdoll.ClampLen( rawImp, 12000f ) : Vector3.Zero;
		var safePos = ZFakeRagdoll.IsFinite( damage.Position ) ? damage.Position : owner.WorldPosition;
		var safeOrig = ZFakeRagdoll.IsFinite( damage.Origin ) ? damage.Origin : safePos;
		var dmgType = damage.Tags.Contains( "blast" ) ? ZDamageType.Blast
			: damage.Tags.Contains( "burn" ) ? ZDamageType.Burn : ZDamageType.Club;
		var req = new ZDamageRequest
		{
			Amount = float.IsFinite( damage.Damage ) ? damage.Damage : 0f,
			Type = dmgType,
			Position = safePos,
			Origin = safeOrig,
			Direction = Vector3.Direction( safeOrig, safePos ),
			Force = safeImp,
			BoneName = bone,
			HitGroup = hg,
			Attacker = damage.Attacker,
			Weapon = damage.Weapon
		};
		owner.Fake?.RecordBoneHit( bone );
		owner.Organism.ApplyDamage( req );
		if ( dmgType == ZDamageType.Blast && safeImp.LengthSquared > 1f && owner.Fake.IsValid() && owner.Fake.IsFaked )
			owner.Fake.QueueBoneForce( bone, safeImp, 0.25f );
	}
}

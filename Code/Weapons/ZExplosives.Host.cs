namespace ZCity;

public static partial class ZBlastUtil
{
	private static void ApplyBlastCameraPunch( ZPlayer ply, Angles punch )
	{
		if ( !ply.IsValid() || ply.IsBot ) return;
		if ( ply.IsLocalHuman ) ply.AddCameraPunch( punch );
		else ply.AddCameraPunchRpc( punch );
	}

	internal static bool IsSoftSurface( Surface surf )
	{
		string n = surf?.ResourceName?.ToLowerInvariant() ?? "";
		return n.Contains( "dirt" ) || n.Contains( "mud" ) || n.Contains( "grass" ) || n.Contains( "sand" )
			|| n.Contains( "gravel" ) || n.Contains( "snow" ) || n.Contains( "flesh" ) || n.Contains( "foliage" );
	}

	public static void Detonate(
		Scene scene, Vector3 pos, float radius, float damage, int shrapnelCount, GameObject attacker, string weaponId,
		bool ignite = false, Vector3? coneDir = null, float coneHalfDeg = 180f, float shrapnelDmg = 40f, float shrapnelPen = 8f, GameObject ignoreEntity = null,
		float shrapnelMaxDist = 0f, float concussionRadiusOverride = 0f, float conePitchMin = 0f, float conePitchMax = 0f, float shrapnelForce = 20f, float shrapnelPenMax = 0f,
		float concussionScale = 1f )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;

		string audioKind = weaponId switch
		{
			"weapon_hg_rpg" or "weapon_hg_rebelrpg" => "rpg",
			"weapon_breachcharge" => "breach",
			"weapon_traitor_ied" => "ied",
			"weapon_claymore" => "claymore",
			"weapon_hg_slam" => "slam",
			"bomb" => "c4",
			"explosive_prop" => "barrel",
			_ => "grenade"
		};
		bool underwater = IsPositionInWater( scene, pos );
		bool hasDirectionalVfx = coneDir.HasValue && coneDir.Value.LengthSquared > 0.001f && coneHalfDeg < 179f;
		var hub = ZBallisticsAudioHub.GetOrCreate( scene );
		hub?.BroadcastExplosionAudioRpc( pos, audioKind, underwater, radius );

		// Multi-layer procedural explosion VFX (flash PointLight, glare, shockwave rings, fireball, dark mushroom smoke, ground dust skirt, sparks/embers, concrete debris)
		hub?.BroadcastExplosionVfxRpc( pos, hasDirectionalVfx ? coneDir.Value.Normal : Vector3.Zero, radius, ignite, underwater, false );
		ZBotController.ReportSoundEvent( scene, pos, MathF.Max( radius * 4.5f, 2200f ), ZBotSoundKind.Explosion, attacker?.GetComponentInParent<ZPlayer>() );

		// Persistent ground + nearby wall/ceiling scorch decals (NO 1-second TemporaryEffect!)
		float scorchDiam = Math.Clamp( radius * 0.52f, 92f, 260f );
		var scorchTr = scene.Trace.Ray( pos + Vector3.Up * 12f, pos + Vector3.Down * 96f )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
			.Run();
		if ( scorchTr.Hit )
			hub?.BroadcastScorchDecalRpc( scorchTr.HitPosition, scorchTr.Normal, scorchDiam, 90f, ZBallisticsAudioHub.GetMovableDecalParentId( scorchTr.GameObject, scorchTr.Body ) );

		if ( !underwater )
		{
			Vector3[] sideDirs = hasDirectionalVfx
				? [coneDir.Value.Normal, -coneDir.Value.Normal, Vector3.Forward, Vector3.Backward, Vector3.Right, Vector3.Left, Vector3.Up]
				: [Vector3.Forward, Vector3.Backward, Vector3.Right, Vector3.Left, Vector3.Up];
			int sideScorches = 0;
			var scorchOrigin = pos + Vector3.Up * 8f;
			float sideProbeDist = Math.Clamp( radius * 0.4f, 64f, 88f );
			foreach ( var sd in sideDirs )
			{
				if ( sideScorches >= 2 ) break;
				var str = scene.Trace.Ray( scorchOrigin, scorchOrigin + sd * sideProbeDist )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( str.Hit && !str.StartedSolid )
				{
					float falloff = Math.Clamp( 1f - str.Distance / 110f, 0.45f, 1f );
					hub?.BroadcastScorchDecalRpc( str.HitPosition, str.Normal, scorchDiam * 0.85f * falloff, 90f, ZBallisticsAudioHub.GetMovableDecalParentId( str.GameObject, str.Body ) );
					sideScorches++;
				}
			}
		}

		// Ignite any leaked flammable gas pools in blast radius
		ZBloodSystem.IgniteGasNear( scene, pos, radius * 0.9f, attacker );

		// Punchy screen shake across all clients (ent_hg_grenade/init.lua:332, sv_explosives.lua:132)
		float shakeAmp = Math.Clamp( 24f + radius * 0.055f + damage * 0.12f, 34f, 88f );
		ZGameManager.Current?.BroadcastScreenShake( pos, shakeAmp, 125f, Math.Clamp( radius / 180f, 1.15f, 3.2f ), MathF.Max( radius * 2.8f, 1100f ) );

		// Safe blast LOS origin (slightly lifted unless immediately below a ceiling)
		var upCheck = scene.Trace.Ray( pos, pos + Vector3.Up * 14f )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
			.Run();
		var blastOrigin = upCheck.Hit ? (pos + upCheck.Normal * 3f) : (pos + Vector3.Up * 8f);
		ZHostDebugOverlay.EmitHostBulletTrace( scene, blastOrigin, blastOrigin + Vector3.Up * 14f, blastOrigin, ZDebugTraceKind.Blast, $"BLAST R={radius:F0}", showMuzzle: true );

		// Concussion shockwave extends well past the lethal blast sphere (ent_hg_grenade/init.lua:271-297)
		float concussionRadius = concussionRadiusOverride > 0f ? concussionRadiusOverride : MathF.Max( radius * 1.55f, 480f );

		// Direct blast damage, shockwave concussion, tinnitus & ragdoll launch
		var blastPlayers = ZPlayer.GetAllInScene( scene );
		var blastPlayerSnap = blastPlayers.Count > 0 ? new List<ZPlayer>( blastPlayers ) : null;
		if ( blastPlayerSnap is not null )
		for ( int pi = 0; pi < blastPlayerSnap.Count; pi++ )
		{
			var ply = blastPlayerSnap[pi];
			if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			var targetPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : (ply.WorldPosition + Vector3.Up * 34f);
			float dist = targetPos.Distance( pos );
			if ( dist > concussionRadius ) continue;

			var losTrace = scene.Trace.Ray( blastOrigin, targetPos )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" );
			if ( ignoreEntity.IsValid() )
				losTrace = losTrace.IgnoreGameObjectHierarchy( ignoreEntity );
			var tr = losTrace.Run();

			// Glass panels do not shield from shockwaves (ent_hg_grenade/init.lua:296)
			bool blockedBySolid = tr.Hit && !(tr.Surface?.ResourceName?.ToLowerInvariant().Contains( "glass" ) ?? false);
			if ( blockedBySolid )
			{
				ZHostDebugOverlay.EmitHostBulletTrace( scene, blastOrigin, tr.HitPosition, blastOrigin, ZDebugTraceKind.Blast, "BLAST BLOCKED", showMuzzle: false );
				// Behind cover: no lethal blast damage, still muffled ear shockwave & pressure jolt if close
				if ( dist < radius * 0.85f )
				{
					float muffleFrac = 1f - dist / MathF.Max( radius * 0.85f, 1f );
					ply.Organism.ApplyTinnitus( 1.8f * muffleFrac );
					ply.Organism.Disorientation = MathF.Min( ply.Organism.Disorientation + 2.5f * muffleFrac, 10f );
					ApplyBlastCameraPunch( ply, new Angles( Game.Random.Float( -5.5f, 5.5f ) * muffleFrac, Game.Random.Float( -5.5f, 5.5f ) * muffleFrac, Game.Random.Float( -4f, 4f ) * muffleFrac ) );
				}
				continue;
			}

			var pushDir = (targetPos - pos).LengthSquared > 0.01f ? (targetPos - pos).Normal : Vector3.Up;
			float concFrac = Math.Clamp( 1f - dist / MathF.Max( concussionRadius, 1f ), 0f, 1f );
			float blastFrac = dist <= radius ? Math.Clamp( 1f - dist / MathF.Max( radius, 1f ), 0f, 1f ) : 0f;
			ZHostDebugOverlay.EmitHostBulletTrace( scene, blastOrigin, targetPos, blastOrigin, ZDebugTraceKind.Blast, blastFrac > 0f ? $"BLAST {damage * blastFrac:F0}" : "CONCUSS", showMuzzle: false );

			// Inner blast zone: linear Source util.BlastDamage falloff + exact BlastDistance + organ shock + ragdoll blast launch
			if ( blastFrac > 0f )
			{
				float dmg = damage * blastFrac;
				ply.Organism.ApplyDamage( new ZDamageRequest
				{
					Amount = dmg,
					Type = ZDamageType.Blast,
					Position = targetPos,
					Origin = pos,
					Direction = pushDir,
					Force = pushDir * (1400f * blastFrac + 350f),
					BlastDistance = MathF.Max( dist, 12f ),
					HitGroup = ZHitGroup.Chest,
					Attacker = attacker,
					WeaponId = weaponId
				} );

				if ( ignite && ply.Organism.Alive )
					ply.Organism.BurnUntil = MathF.Max( ply.Organism.BurnUntil, Time.Now + 6f * blastFrac + 2f );

				// Knockdown & launch standing or faked players via blast shockwave impulse
				var launchVel = pushDir * (420f * blastFrac + 120f) + Vector3.Up * (180f * blastFrac + 60f);
				if ( ply.Organism.Alive && (blastFrac > 0.28f || dmg >= 30f) )
				{
					if ( ply.Fake?.IsFaked == true )
						ply.Fake.QueueBoneForce( "pelvis", launchVel * 65f, 0.25f );
					else
						ply.Fake?.EnterFake( involuntary: true, extraImpulse: launchVel );
				}
			}

			// Concussion & tinnitus ring (ent_hg_grenade/init.lua:282-292: 6*dis disorientation, 5*dis tinnitus; no double-add over ApplyDamage inner blast!)
			if ( ply.Organism.Alive )
			{
				float cScale = Math.Clamp( concussionScale, 0.25f, 2f );
				float concDis = 6f * concFrac * cScale;
				float concTin = 5f * concFrac * cScale;
				if ( blastFrac > 0f )
				{
					// ZOrganism.Damage.cs:132-133 already applied blast tinnitus & disorientation; only lift to concussion floor
					ply.Organism.Disorientation = MathF.Min( MathF.Max( ply.Organism.Disorientation, concDis ), 10f );
					if ( concTin > 0.75f )
						ply.Organism.ApplyTinnitus( Math.Clamp( concTin, 0.75f, 10f ) );
				}
				else
				{
					ply.Organism.Disorientation = MathF.Min( ply.Organism.Disorientation + concDis, 10f );
					if ( concTin > 0.5f )
						ply.Organism.ApplyTinnitus( Math.Clamp( concTin, 0.75f, 10f ) );
				}
				ply.Organism.AddNaturalAdrenaline( 1.2f * concFrac );
				ply.Organism.FearAdd = MathF.Min( ply.Organism.FearAdd + 0.6f * concFrac, 1f );
				float punchMul = concFrac * MathF.Min( cScale, 1.5f );
				ApplyBlastCameraPunch( ply, new Angles(
					Game.Random.Float( -13f, 13f ) * punchMul,
					Game.Random.Float( -13f, 13f ) * punchMul,
					Game.Random.Float( -10f, 10f ) * punchMul ) );
			}
		}

		// Blast impulse & gore on nearby dead corpses (wake frozen corpses cleanly on shockwave!)
		var blastCorpses = ZCorpse.GetAllInScene( scene );
		var blastCorpseSnap = blastCorpses.Count > 0 ? new List<ZCorpse>( blastCorpses ) : null;
		if ( blastCorpseSnap is not null )
		for ( int ci = 0; ci < blastCorpseSnap.Count; ci++ )
		{
			var corpse = blastCorpseSnap[ci];
			if ( !corpse.IsValid() ) continue;
			var cPos = corpse.GetCenter();
			float dist = cPos.Distance( pos );
			if ( dist > radius * 1.1f ) continue;
			corpse.WakePhysics();
			float frac = Math.Clamp( 1f - dist / MathF.Max( radius * 1.1f, 1f ), 0f, 1f );
			var pushDir = (cPos - pos).LengthSquared > 0.01f ? (cPos - pos).Normal : Vector3.Up;
			corpse.OnDamage( new DamageInfo( damage * frac, attacker, null )
			{
				Position = cPos,
				Origin = pos,
				Impulse = pushDir * (22000f * frac) + Vector3.Up * (6000f * frac)
			} );
		}

		// Blast doors (measured to door center, not hinge origin)
		if ( ZDoor.All.Count > 0 )
		{
			var doorSnap = new List<ZDoor>( ZDoor.All );
			for ( int di = 0; di < doorSnap.Count; di++ )
			{
				var door = doorSnap[di];
				if ( !door.IsValid() || door.Scene != scene || door.IsBroken ) continue;
				var doorCenter = door.GetDoorCenter();
				float dist = doorCenter.Distance( pos );
				if ( dist < radius * 0.7f )
				{
					var push = (doorCenter - pos).LengthSquared > 0.01f ? (doorCenter - pos).Normal : Vector3.Up;
					door.DamageDoor( damage * (1f - dist / MathF.Max( radius, 1f )) * 2.5f, attacker, push );
				}
			}
		}

		// Blast loose dynamic physics props (crates, cans, dropped pickups)
		foreach ( var rb in scene.GetAllComponents<Rigidbody>().ToArray() )
		{
			if ( !rb.IsValid() || rb.GameObject == ignoreEntity ) continue;
			if ( rb.GameObject.Tags.Has( "player" ) || rb.GameObject.Tags.Has( "ragdoll" ) || rb.GameObject.Tags.Has( "effect" ) ) continue;
			float dist = rb.WorldPosition.Distance( pos );
			if ( dist > radius * 1.2f || dist < 1f ) continue;
			float frac = Math.Clamp( 1f - dist / MathF.Max( radius * 1.2f, 1f ), 0f, 1f );
			var pushDir = (rb.WorldPosition - pos).Normal;
			rb.ApplyImpulseAt( rb.WorldPosition, (pushDir * 520f + Vector3.Up * 190f) * frac * Math.Clamp( rb.MassOverride > 0f ? rb.MassOverride : 6f, 1f, 30f ) );
		}

		// Chain-detonate nearby placed explosives & unexploded RPG duds (zero-scan static registries!)
		if ( ZPlacedExplosive.All.Count > 0 )
		{
			var peSnap = new List<ZPlacedExplosive>( ZPlacedExplosive.All );
			for ( int i = 0; i < peSnap.Count; i++ )
			{
				var pe = peSnap[i];
				if ( pe.IsValid() && pe.Scene == scene && pe.GameObject != ignoreEntity && pe.WeaponId != "weapon_breachcharge" && pe.WorldPosition.Distance( pos ) < radius * 0.65f )
					pe.TriggerDetonate( attacker, instant: true );
			}
		}
		if ( ZUnexplodedRocket.All.Count > 0 )
		{
			var dudSnap = new List<ZUnexplodedRocket>( ZUnexplodedRocket.All );
			for ( int i = 0; i < dudSnap.Count; i++ )
			{
				var dud = dudSnap[i];
				if ( dud.IsValid() && dud.Scene == scene && dud.GameObject != ignoreEntity && dud.WorldPosition.Distance( pos ) < radius * 0.65f )
					dud.OnDamage( new DamageInfo( damage, attacker, null ) { Position = dud.WorldPosition, Origin = pos } );
			}
		}
		if ( ZDoorWedge.All.Count > 0 )
		{
			var wedgeSnap = new List<ZDoorWedge>( ZDoorWedge.All );
			for ( int i = 0; i < wedgeSnap.Count; i++ )
			{
				var wedge = wedgeSnap[i];
				if ( wedge.IsValid() && wedge.Scene == scene && wedge.WorldPosition.Distance( pos ) < radius * 0.7f )
					wedge.OnDamage( new DamageInfo( damage, attacker, null ) { Position = wedge.WorldPosition, Origin = pos } );
			}
		}
		if ( ZMotionDetector.All.Count > 0 )
		{
			var detSnap = new List<ZMotionDetector>( ZMotionDetector.All );
			for ( int i = 0; i < detSnap.Count; i++ )
			{
				var det = detSnap[i];
				if ( det.IsValid() && det.Scene == scene && det.WorldPosition.Distance( pos ) < radius * 0.75f )
					det.OnDamage( new DamageInfo( damage, attacker, null ) { Position = det.WorldPosition, Origin = pos } );
			}
		}

		// Chain-detonate explosive barrels (isBlast = true so blast always damages barrels)
		if ( ZExplosiveProp.All.Count > 0 )
		{
			var epSnap = new List<ZExplosiveProp>( ZExplosiveProp.All );
			for ( int i = 0; i < epSnap.Count; i++ )
			{
				var ep = epSnap[i];
				if ( !ep.IsValid() || ep.Scene != scene || ep.GameObject == ignoreEntity ) continue;
				float dist = ep.WorldPosition.Distance( pos );
				if ( dist < radius * 0.85f )
					ep.TakeHit( damage * (1f - dist / MathF.Max( radius, 1f )) * 1.4f, attacker, isBurn: ignite, isBlast: true );
			}
		}

		var lootAll = ZLootProp.GetAllInScene( scene );
		if ( lootAll.Count > 0 )
		{
			var lpSnap = new List<ZLootProp>( lootAll );
			var atkPly = attacker?.GetComponentInParent<ZPlayer>();
			for ( int i = 0; i < lpSnap.Count; i++ )
			{
				var lp = lpSnap[i];
				if ( !lp.IsValid() || lp.IsBroken || lp.GameObject == ignoreEntity ) continue;
				float dist = lp.GetCenter().Distance( pos );
				if ( dist < radius * 0.85f )
					lp.TakeDamage( damage * (1f - dist / MathF.Max( radius, 1f )) * 1.6f, atkPly );
			}
		}

		// Full-density Lua fragmentation via two-stage ray-sphere pre-filter (ent_hg_grenade/init.lua:341-374):
		// Evaluates ALL shrapnelCount (up to 2800) exact Lua rays in pure math (<0.1ms), firing real ZBallistics traces
		// only for entity-intersecting rays (capped <=192 total / <=32 per target) plus <=56 evenly-spaced wall/spark rays.
		int totalRays = Math.Clamp( shrapnelCount, 0, 2800 );
		if ( totalRays > 0 )
		{
			bool isDirectional = coneDir.HasValue && coneDir.Value.LengthSquared > 0.001f && coneHalfDeg < 179f;
			var baseConeRot = isDirectional ? ZBallistics.SafeLookAt( coneDir.Value.Normal ) : Rotation.Identity;
			var shrapOrigin = isDirectional ? pos + coneDir.Value.Normal * 4f : blastOrigin;
			bool hasCustomPitch = MathF.Abs( conePitchMax - conePitchMin ) > 0.01f;
			float rayMaxDist = shrapnelMaxDist > 0f
				? shrapnelMaxDist
				: (isDirectional ? MathF.Max( radius * 2.8f, 900f ) : radius * 2.2f);

			var candidates = new List<(Vector3 Center, float RadiusSq)>( 24 );
			var candPlayers = ZPlayer.GetAllInScene( scene );
			for ( int i = 0; i < candPlayers.Count; i++ )
			{
				var ply = candPlayers[i];
				if ( !ply.IsValid() || ply.GameObject == ignoreEntity || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
				bool faked = ply.Fake?.IsFaked == true;
				var center = faked ? ply.Fake.GetPelvisPosition() : (ply.WorldPosition + Vector3.Up * 36f);
				float candRad = faked ? 30f : 42f;
				if ( center.Distance( shrapOrigin ) <= rayMaxDist + candRad )
					candidates.Add( (center, candRad * candRad) );
			}
			var candCorpses = ZCorpse.GetAllInScene( scene );
			for ( int i = 0; i < candCorpses.Count; i++ )
			{
				var corpse = candCorpses[i];
				if ( !corpse.IsValid() ) continue;
				var center = corpse.GetCenter();
				if ( center.Distance( shrapOrigin ) <= rayMaxDist + 32f )
					candidates.Add( (center, 32f * 32f) );
			}
			foreach ( var door in ZDoor.All )
			{
				if ( !door.IsValid() || door.Scene != scene || door.IsBroken ) continue;
				var center = door.GetDoorCenter();
				if ( center.Distance( shrapOrigin ) <= rayMaxDist + 56f )
					candidates.Add( (center, 56f * 56f) );
			}
			foreach ( var ep in ZExplosiveProp.All )
			{
				if ( !ep.IsValid() || ep.Scene != scene || ep.GameObject == ignoreEntity ) continue;
				var center = ep.WorldPosition + Vector3.Up * 18f;
				if ( center.Distance( shrapOrigin ) <= rayMaxDist + 32f )
					candidates.Add( (center, 32f * 32f) );
			}

			int candCount = candidates.Count;
			int[] perCandHits = candCount > 0 ? new int[candCount] : null;
			int entityRaysFired = 0;
			int worldRaysFired = 0;
			int maxWorldRays = Math.Min( 56, totalRays );
			int worldStride = Math.Max( 1, totalRays / Math.Max( maxWorldRays, 1 ) );

			for ( int i = 0; i < totalRays; i++ )
			{
				Vector3 dir;
				if ( isDirectional )
				{
					float yaw = Game.Random.Float( -coneHalfDeg, coneHalfDeg );
					float pitch = hasCustomPitch
						? Game.Random.Float( conePitchMin, conePitchMax )
						: Game.Random.Float( -coneHalfDeg * 0.4f, coneHalfDeg * 0.35f );
					var localDir = Rotation.From( pitch, yaw, 0f ) * Vector3.Forward;
					dir = (baseConeRot * localDir).Normal;
				}
				else
				{
					var r = Vector3.Random;
					dir = r.LengthSquared > 0.001f ? r.Normal : Vector3.Forward;
					// Exact ent_hg_grenade/init.lua:345 horizontal fragmentation concentration
					dir.z = dir.z > 0f ? MathF.Abs( dir.z - 0.5f ) : -MathF.Abs( dir.z + 0.5f );
					dir = dir.LengthSquared > 0.001f ? dir.Normal : Vector3.Forward;
				}

				int matchedCand = -1;
				if ( candCount > 0 && entityRaysFired < 192 )
				{
					float bestProj = float.MaxValue;
					for ( int c = 0; c < candCount; c++ )
					{
						if ( perCandHits[c] >= 32 ) continue;
						var toC = candidates[c].Center - shrapOrigin;
						float distSq = toC.LengthSquared;
						float proj = Vector3.Dot( toC, dir );
						if ( distSq <= candidates[c].RadiusSq )
						{
							if ( proj > -12f && proj < bestProj )
							{
								bestProj = proj;
								matchedCand = c;
							}
						}
						else if ( proj > 0f && proj < rayMaxDist && proj < bestProj )
						{
							if ( distSq - proj * proj <= candidates[c].RadiusSq )
							{
								bestProj = proj;
								matchedCand = c;
							}
						}
					}
				}

				bool fireReal = false;
				if ( matchedCand >= 0 )
				{
					perCandHits[matchedCand]++;
					entityRaysFired++;
					fireReal = true;
				}
				else if ( worldRaysFired < maxWorldRays && (i % worldStride) == 0 )
				{
					worldRaysFired++;
					fireReal = true;
				}

				if ( !fireReal ) continue;

				float rayPen = shrapnelPenMax > shrapnelPen ? Game.Random.Float( shrapnelPen, shrapnelPenMax ) : shrapnelPen;
				ZBallistics.Fire( scene, new ZBulletParams
				{
					Origin = shrapOrigin,
					Direction = dir,
					Damage = shrapnelDmg,
					Force = shrapnelForce,
					Penetration = rayPen,
					Diameter = 4f,
					SpeedMeters = 620f,
					Pellets = 1,
					MaxDistance = rayMaxDist,
					Attacker = attacker,
					WeaponId = weaponId,
					IsShrapnel = true,
					DontUsePhysBullets = true
				} );
			}
		}

		if ( ignite )
			ZFireZone.Spawn( scene, pos, 18f, attacker );
	}
}

public sealed partial class ZThrownGrenade
{
	public static GameObject Spawn( Scene scene, string weaponId, Vector3 pos, Vector3 vel, float fuse, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, $"Nade_{weaponId}" );
		go.Tags.Add( "projectile" );
		go.WorldPosition = pos;

		var rb = go.AddComponent<Rigidbody>();
		if ( weaponId == "weapon_hg_smokenade_tpik" )
		{
			var box = go.AddComponent<BoxCollider>();
			box.Scale = new Vector3( 3.2f, 3.2f, 7.5f );
			box.Friction = 0.85f;
			box.Elasticity = 0.15f;
			rb.MassOverride = 2.0f;
			rb.LinearDamping = 0.55f;
			rb.AngularDamping = 1.8f;
		}
		else
		{
			var col = go.AddComponent<SphereCollider>();
			col.Radius = 3f;
			col.Friction = 0.65f;
			col.Elasticity = 0.25f;
			rb.MassOverride = weaponId == "weapon_hg_snowball" ? 2.0f : 0.6f;
			rb.LinearDamping = 0.25f;
			rb.AngularDamping = 0.9f;
		}
		rb.Velocity = vel;
		rb.AngularVelocity = Vector3.Random * 10f;

		var g = go.AddComponent<ZThrownGrenade>();
		g.WeaponId = weaponId ?? "";
		g.Attacker = attacker;
		g._spawnedAt = Time.Now;

		// Exact per-grenade fuse & flight loop setup
		if ( weaponId == "weapon_hg_smokenade_tpik" )
		{
			// Smoke ignites immediately when thrown (ent_hg_smokenade/init.lua:28-53)
			g.IsSmoking = true;
			g._smokeEndAt = Time.Now + 24f;
			g.DetonateAt = float.MaxValue;
		}
		else if ( weaponId is "weapon_hg_molotov_tpik" or "weapon_hg_snowball" )
		{
			// Molotov and Snowball NEVER explode on fuse timer!
			g.DetonateAt = float.MaxValue;
			g.IsBurningFlight = weaponId == "weapon_hg_molotov_tpik";
		}
		else if ( weaponId == "weapon_hg_pipebomb_tpik" )
		{
			// Pipebomb erratic fuse 2..7s only for uncooked throws (preserves cooked fuses; #439 #9)
			float finalFuse = fuse >= 3.95f ? Game.Random.Float( 2f, 7f ) : MathF.Max( fuse, 0.05f );
			g.DetonateAt = Time.Now + finalFuse;
			g.IsBurningFlight = true;
		}
		else
		{
			g.DetonateAt = Time.Now + MathF.Max( fuse, 0.05f );
		}

		go.NetworkSpawn( true, null );
		return go;
	}

	/// <summary>Spawns a welded grenade tripwire trap (F1 / RGD-5 / Type-59) that arms with a 1s fuse on trip or disturb.</summary>
	public static GameObject SpawnTripwire( Scene scene, string weaponId, Vector3 grenadePos, Vector3 anchorPos, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, $"TripNade_{weaponId}" );
		go.Tags.Add( "solid" );
		go.WorldPosition = grenadePos;

		var col = go.AddComponent<SphereCollider>();
		col.Radius = 3.5f;

		var g = go.AddComponent<ZThrownGrenade>();
		g.WeaponId = weaponId ?? "weapon_hg_f1_tpik";
		g.Attacker = attacker;
		g.IsTripwireTrap = true;
		g.TripwireAnchor = anchorPos;
		g._tripOrigin = grenadePos;
		g.DetonateAt = float.MaxValue;
		g._spawnedAt = Time.Now;
		go.NetworkSpawn( true, null );

		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedPoolRpc( grenadePos, "toolbox", 0.55f, Game.Random.Float( 0.95f, 1.05f ), 900f );
		return go;
	}

	/// <summary>Live grenade E-pickup / disarm-tripwire helper (ent_hg_grenade/init.lua:32-37).</summary>
	public bool TryPickupLive( ZPlayer ply )
	{
		if ( !Networking.IsHost || _detonated || !ply.IsValid() || !ply.Inventory.IsValid() ) return false;
		if ( ply.WorldPosition.Distance( WorldPosition ) > 110f ) return false;

		if ( IsTripwireTrap && !_tripTripped )
		{
			ply.Inventory.Give( WeaponId, 0, equip: false );
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.GunFoley, 0.55f, 1f );
			GameObject.Destroy();
			return true;
		}
		if ( _dudded || WeaponId == "weapon_hg_snowball" )
		{
			ply.Inventory.Give( WeaponId, 0, equip: false );
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.GunFoley, 0.55f, 1f );
			GameObject.Destroy();
			return true;
		}
		return false;
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _detonated ) return;
		if ( damage.Damage < 1f ) return;

		if ( WeaponId == "weapon_hg_snowball" )
		{
			Explode();
			return;
		}
		if ( WeaponId == "weapon_hg_molotov_tpik" && Time.Now - _spawnedAt >= 2f )
		{
			Explode();
			return;
		}
		if ( IsTripwireTrap && !_tripTripped )
		{
			ArmTripwire();
		}
	}

	private void ArmTripwire()
	{
		if ( _tripTripped ) return;
		_tripTripped = true;
		IsTripwireTrap = false;
		DetonateAt = Time.Now + 1.0f;
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/weapons/m67/m67_spooneject.wav.vsnd", ZSounds.PinPull, 0.7f, 1.15f, 1200f );
	}

	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _detonated ) return;
		if ( Time.Now - _spawnedAt < 0.06f ) return;

		float impactSpeed = MathF.Max( MathF.Abs( collision.Contact.NormalSpeed ), collision.Contact.Speed.Length );

		// Impact grenade detonates immediately on contact (> 45 HU/s after 0.08s arming; ent_hg_grenade_impact/init.lua:6)
		if ( WeaponId == "weapon_hg_legacy_grenade_impact" && Time.Now - _spawnedAt >= 0.08f && impactSpeed > 45f )
		{
			Explode();
			return;
		}

		// Molotov shatters ONLY on high-speed impact (> 200 HU/s; ent_hg_molotov/init.lua:25-34)
		if ( WeaponId == "weapon_hg_molotov_tpik" )
		{
			if ( impactSpeed > 200f )
			{
				Explode();
				return;
			}
			if ( impactSpeed > 45f && Time.Now >= _nextBounceSound )
			{
				_nextBounceSound = Time.Now + 0.18f;
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( collision.Contact.Point, ZSounds.ImpactGlass, Math.Clamp( impactSpeed / 300f, 0.2f, 0.6f ), Game.Random.Float( 0.95f, 1.08f ) );
			}
			return;
		}

		// Snowball shatters at > 120 HU/s without artificial 3 club dmg / 0.8 disorientation (ent_hg_snowball/init.lua:19-84)
		if ( WeaponId == "weapon_hg_snowball" )
		{
			if ( impactSpeed > 120f )
			{
				Explode();
				return;
			}
			return;
		}

		// Smoke grenade floor-impact damping so it settles realistically instead of rolling forever
		if ( WeaponId == "weapon_hg_smokenade_tpik" && collision.Contact.Normal.z > 0.55f )
		{
			var sRb = GetComponent<Rigidbody>();
			if ( sRb.IsValid() )
			{
				var v = sRb.Velocity;
				sRb.Velocity = new Vector3( v.x * 0.48f, v.y * 0.48f, v.z * 0.40f );
				sRb.AngularVelocity *= 0.50f;
			}
		}

		// Metallic grenade bounce sound broadcast to all clients (physics/metal/metal_grenade_impact_hard1..3.wav)
		if ( impactSpeed > 45f && Time.Now >= _nextBounceSound )
		{
			_nextBounceSound = Time.Now + 0.16f;
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedPoolRpc(
				collision.Contact.Point, "grenade_bounce",
				Math.Clamp( impactSpeed / 400f, 0.25f, 0.72f ),
				Game.Random.Float( 0.95f, 1.05f ), 1400f );
		}
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || _detonated ) return;

		if ( _dudded )
		{
			if ( Time.Now >= _dudExpireAt )
			{
				CleanupClientEffects();
				GameObject.Destroy();
			}
			return;
		}

		// Tripwire detection
		if ( IsTripwireTrap && !_tripTripped )
		{
			if ( WorldPosition.Distance( _tripOrigin ) > 20f )
			{
				ArmTripwire();
				return;
			}
			if ( Time.Now - _spawnedAt >= 0.4f )
			{
				var tripTr = Scene.Trace.Ray( WorldPosition, TripwireAnchor )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( tripTr.Hit && (tripTr.GameObject?.GetComponentInParent<ZPlayer>().IsValid() == true
					|| tripTr.GameObject?.GetComponentInParent<ZRagdollBridge>().IsValid() == true
					|| (tripTr.Body is not null && tripTr.Body.Velocity.LengthSquared > 100f)) )
				{
					ArmTripwire();
					return;
				}
			}
			return;
		}

		if ( _smokeDestroyAt > 0f )
		{
			if ( Time.Now >= _smokeDestroyAt )
			{
				CleanupClientEffects();
				GameObject.Destroy();
			}
			return;
		}

		// Smoke grenade pours dense smoke for 24s, damps floor sliding, and keeps the entity alive briefly so remote clients stop emitting gracefully
		if ( IsSmoking )
		{
			float age = Time.Now - _spawnedAt;
			if ( age >= 0.12f )
			{
				var rb = GetComponent<Rigidbody>();
				if ( rb.IsValid() )
				{
					var floorTr = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 6.5f )
						.IgnoreGameObjectHierarchy( GameObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile", "debris" )
						.Run();
					if ( floorTr.Hit )
					{
						float dt = Math.Clamp( Time.Delta, 0f, 0.1f );
						float hDamp = MathF.Exp( -4.2f * dt );
						float aDamp = MathF.Exp( -5.0f * dt );
						var v = rb.Velocity;
						v = new Vector3( v.x * hDamp, v.y * hDamp, v.z );
						if ( v.WithZ( 0f ).LengthSquared < 64f && MathF.Abs( v.z ) < 12f )
						{
							rb.Velocity = Vector3.Zero;
							rb.AngularVelocity = Vector3.Zero;
						}
						else
						{
							rb.Velocity = v;
							rb.AngularVelocity *= aDamp;
						}
					}
				}
			}
			if ( Time.Now >= _smokeEndAt )
			{
				IsSmoking = false;
				_smokeDestroyAt = Time.Now + 6f;
				CleanupClientEffects();
				return;
			}
			return;
		}

		// Molotov low-speed / water extinguish -> reverts to pickable weapon_hg_molotov_tpik (ent_hg_molotov/init.lua:45-68)
		if ( WeaponId == "weapon_hg_molotov_tpik" )
		{
			if ( Time.Now - _spawnedAt >= 0.45f )
			{
				var rb = GetComponent<Rigidbody>();
				bool inWater = ZBlastUtil.IsPositionInWater( Scene, WorldPosition );
				if ( inWater || (rb.IsValid() && rb.Velocity.Length < 50f) )
				{
					_detonated = true;
					IsBurningFlight = false;
					CleanupClientEffects();
					ZWorldPickup.SpawnWeapon( Scene, ZWeaponItem.Create( "weapon_hg_molotov_tpik" ), WorldPosition + Vector3.Up * 2f, Vector3.Zero );
					GameObject.Destroy();
					return;
				}
			}
			return;
		}

		// Snowball shatters in water or after 30s cleanup (never on 4s fuse!)
		if ( WeaponId == "weapon_hg_snowball" )
		{
			if ( ZBlastUtil.IsPositionInWater( Scene, WorldPosition ) )
			{
				Explode();
				return;
			}
			if ( Time.Now - _spawnedAt > 30f )
			{
				CleanupClientEffects();
				GameObject.Destroy();
			}
			return;
		}

		// HL2 frag escalating tick: 0.5 * max(rem / 2.25, 0.5) with weapons/grenade/tick1.wav (#450 #2 normalized cache key)
		if ( WeaponId == "weapon_hg_hl2nade_tpik" && Time.Now >= _nextTickEffect )
		{
			float rem = MathF.Max( DetonateAt - Time.Now, 0f );
			float interval = 0.5f * MathF.Max( rem / 2.25f, 0.5f );
			_nextTickEffect = Time.Now + interval;
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/weapons/grenade/tick1.wav.vsnd", ZSounds.BombBeep, 0.72f, 1.0f, 1600f );
		}

		if ( Time.Now >= DetonateAt )
			Explode();
	}

	private void Explode()
	{
		if ( _detonated ) return;
		_detonated = true;
		IsBurningFlight = false;
		var pos = WorldPosition;

		// Flashbang (ent_hg_grenade_flashbang/init.lua:11-118)
		if ( WeaponId == "weapon_hg_flashbang_tpik" )
		{
			// 1% dud chance
			if ( Game.Random.Int( 1, 100 ) == 1 )
			{
				HandleDud( pos );
				return;
			}

			var fbHub = ZBallisticsAudioHub.GetOrCreate( Scene );
			fbHub?.BroadcastFlashbangAudioRpc( pos );
			fbHub?.BroadcastExplosionVfxRpc( pos + Vector3.Up * 4f, Vector3.Zero, 220f, false, false, true );
			var fbFloor = Scene.Trace.Ray( pos + Vector3.Up * 8f, pos + Vector3.Down * 48f )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( fbFloor.Hit )
				fbHub?.BroadcastScorchDecalRpc( fbFloor.HitPosition, fbFloor.Normal, 54f, 45f, ZBallisticsAudioHub.GetMovableDecalParentId( fbFloor.GameObject, fbFloor.Body ) );
			ZGameManager.Current?.BroadcastScreenShake( pos, 36f, 125f, 1.25f, 750f );

			var fbPlayers = ZPlayer.GetAllInScene( Scene );
			var fbSnap = fbPlayers.Count > 0 ? new List<ZPlayer>( fbPlayers ) : null;
			if ( fbSnap is not null )
			for ( int pi = 0; pi < fbSnap.Count; pi++ )
			{
				var ply = fbSnap[pi];
				if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
				var eye = ply.GetEyeTransform();
				// Exact Lua: close burn/blast/disorientation measure distance to player body/feet, NOT 64u-high eyes!
				var bodyPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : ply.WorldPosition;
				float bodyDist = bodyPos.Distance( pos );
				float eyeDist = eye.Position.Distance( pos );

				if ( eyeDist > 700f && bodyDist > 300f ) continue;

				var losOrigin = pos + Vector3.Up * 6f;
				var los = Scene.Trace.Ray( losOrigin, eye.Position )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( los.Hit )
				{
					ZHostDebugOverlay.EmitHostBulletTrace( Scene, losOrigin, los.HitPosition, losOrigin, ZDebugTraceKind.Blast, "FLASH BLOCKED", showMuzzle: false );
					continue;
				}
				ZHostDebugOverlay.EmitHostBulletTrace( Scene, losOrigin, eye.Position, losOrigin, ZDebugTraceKind.Blast, "FLASH LOS", showMuzzle: false );

				// Close-range flashbang burn (<=20u, 50 Burn) & blast (<=30u, 75 Blast)
				if ( bodyDist <= 20f )
				{
					ply.Organism.ApplyDamage( new ZDamageRequest
					{
						Amount = 50f, Type = ZDamageType.Burn, Position = bodyPos, Origin = pos,
						Direction = (bodyPos - pos).Normal, Attacker = Attacker, WeaponId = WeaponId
					} );
				}
				if ( bodyDist <= 30f )
				{
					ply.Organism.ApplyDamage( new ZDamageRequest
					{
						Amount = 75f, Type = ZDamageType.Blast, Position = bodyPos, Origin = pos,
						Direction = (bodyPos - pos).Normal, BlastDistance = MathF.Max( bodyDist, 12f ),
						Attacker = Attacker, WeaponId = WeaponId
					} );
				}

				if ( !ply.Organism.Alive ) continue;

				if ( bodyDist <= 300f )
				{
					float disFrac = 1f - bodyDist / 300f;
					ply.Organism.Disorientation = MathF.Min( ply.Organism.Disorientation + 4.5f * disFrac + 1f, 10f );
					if ( bodyDist < 160f )
						ply.Organism.LightStunPlayer( 1.5f * disFrac + 0.5f );
				}

				// Blindness radius = 700u, triggers strictly when looking toward flash (dot > 0.5f; ent_hg_grenade_flashbang/init.lua)
				if ( eyeDist <= 700f )
				{
					float frac = Math.Clamp( 1f - eyeDist / 700f, 0f, 1f );
					ply.Organism.ApplyTinnitus( 6f * frac + 1f );
					float dot = Vector3.Dot( eye.Forward, (pos - eye.Position).Normal );
					if ( dot > 0.5f )
					{
						float blindSec = 6.5f * frac + 1.5f;
						ply.Organism.FlashBlindUntil = MathF.Max( ply.Organism.FlashBlindUntil, Time.Now + blindSec );
					}
				}
			}
			CleanupClientEffects();
			GameObject.Destroy();
			return;
		}

		// Molotov shatter (ent_hg_molotov/init.lua:25-34) — wide fire scatter (8-10 zones) + core flame splash + floor scorch
		if ( WeaponId == "weapon_hg_molotov_tpik" )
		{
			var molHub = ZBallisticsAudioHub.GetOrCreate( Scene );
			molHub?.BroadcastMolotovShatterRpc( pos );
			molHub?.BroadcastFlameSplashRpc( pos + Vector3.Up * 6f, Rotation.Identity, 1.45f, 1.8f, false );
			var molFloor = Scene.Trace.Ray( pos + Vector3.Up * 12f, pos + Vector3.Down * 64f )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( molFloor.Hit )
				molHub?.BroadcastScorchDecalRpc( molFloor.HitPosition, molFloor.Normal, 110f, 65f, ZBallisticsAudioHub.GetMovableDecalParentId( molFloor.GameObject, molFloor.Body ) );
			ZBloodSystem.IgniteGasNear( Scene, pos, 140f, Attacker );

			ZFireZone.Spawn( Scene, pos, 20f, Attacker );
			int radialZones = Game.Random.Int( 7, 9 );
			for ( int i = 0; i < radialZones; i++ )
			{
				float ang = (i / (float)radialZones) * MathF.PI * 2f + Game.Random.Float( -0.35f, 0.35f );
				float rad = Game.Random.Float( 32f, 110f );
				var off = new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 12f );
				ZFireZone.Spawn( Scene, pos + off, Game.Random.Float( 14f, 20f ), Attacker );
			}

			var molOrigin = pos + Vector3.Up * 12f;
			var molPlayers = ZPlayer.GetAllInScene( Scene );
			var molSnap = molPlayers.Count > 0 ? new List<ZPlayer>( molPlayers ) : null;
			if ( molSnap is not null )
			for ( int pi = 0; pi < molSnap.Count; pi++ )
			{
				var ply = molSnap[pi];
				if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
				var pPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : ply.WorldPosition;
				if ( pPos.Distance( pos ) <= 120f )
				{
					var molLos = Scene.Trace.Ray( molOrigin, pPos + Vector3.Up * 18f )
						.IgnoreGameObjectHierarchy( GameObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
						.Run();
					if ( molLos.Hit ) continue;
					ply.Organism.BurnUntil = MathF.Max( ply.Organism.BurnUntil, Time.Now + 6f );
					ply.Organism.ApplyDamage( new ZDamageRequest { Amount = 14f, Type = ZDamageType.Burn, Position = pPos, Origin = pos, Attacker = Attacker, WeaponId = WeaponId } );
				}
			}

			CleanupClientEffects();
			GameObject.Destroy();
			return;
		}

		// Snowball splatter & extinguish ZFireZone within 24u (ent_hg_snowball/init.lua:63-70)
		if ( WeaponId == "weapon_hg_snowball" )
		{
			var sbHub = ZBallisticsAudioHub.GetOrCreate( Scene );
			sbHub?.BroadcastMountedPoolRpc( pos, "snowball", 0.72f, Game.Random.Float( 0.95f, 1.08f ), 1100f );
			sbHub?.BroadcastPuffVfxRpc( pos, Vector3.Up, new Color( 0.94f, 0.96f, 1f, 0.9f ), 0.95f, 1.0f );
			var sbFires = ZFireZone.GetAllInScene( Scene );
			for ( int fi = sbFires.Count - 1; fi >= 0; fi-- )
			{
				var fire = sbFires[fi];
				if ( fire.IsValid() && fire.WorldPosition.DistanceSquared( pos ) <= 24f * 24f )
					fire.Extinguish( 5f );
			}
			CleanupClientEffects();
			GameObject.Destroy();
			return;
		}

		// Authentic dud chances (PoopBomb): 1% F1/M67/RGD-5/HL2, 2% Type-59, 4% Pipebomb
		int dudChance = WeaponId switch
		{
			"weapon_hg_pipebomb_tpik" => 4,
			"weapon_hg_type59_tpik" => 2,
			_ => 1
		};
		if ( Game.Random.Int( 1, 100 ) <= dudChance )
		{
			HandleDud( pos );
			return;
		}

		// BlastDis / 0.01905, BlastDamage, 2x Fragmentation & Penetration stats (ent_hg_grenade*.lua)
		var (radius, dmg, shrap, shrapPen) = WeaponId switch
		{
			"weapon_hg_f1_tpik" => (420f, 35f, 1800, 8f),
			"weapon_hg_grenade_tpik" or "weapon_hg_m67_tpik" => (262f, 35f, 1400, 8f),
			"weapon_hg_rgd_tpik" or "weapon_hg_rgd5_tpik" => (262f, 35f, 1920, 8f),
			"weapon_hg_type59_tpik" => (262f, 35f, 1800, 8f),
			"weapon_hg_shg_tpik" or "weapon_hg_shg" => (420f, 35f, 1920, 10f),
			"weapon_hg_hl2nade_tpik" => (262f, 35f, 1280, 8f),
			"weapon_hg_pipebomb_tpik" => (210f, 35f, 1080, 8f),
			"weapon_hg_legacy_grenade_impact" => (262f, 35f, 1400, 8f),
			_ => (262f, 35f, 1400, 8f)
		};

		ZBlastUtil.Detonate(
			Scene, pos, radius, dmg, shrap, Attacker, WeaponId,
			ignite: false, shrapnelPen: shrapPen, ignoreEntity: GameObject, concussionRadiusOverride: MathF.Max( radius, 315f ) );
		CleanupClientEffects();
		GameObject.Destroy();
	}

	private void HandleDud( Vector3 pos )
	{
		_detonated = false;
		_dudded = true;
		_dudExpireAt = Time.Now + 18f;
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( pos, "mount://gmod/sound/weapons/p99/slideback.wav.vsnd", ZSounds.DryFire, 0.7f, 1.0f, 1000f );
	}
}

public sealed partial class ZPlacedExplosive
{
	public static GameObject Spawn( Scene scene, string weaponId, Vector3 pos, Rotation rot, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		bool isIed = weaponId == "weapon_traitor_ied";
		var go = new GameObject( true, $"Placed_{weaponId}" );
		go.Tags.Add( "solid" );
		go.WorldTransform = new Transform( pos, rot, 1f );

		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = isIed ? new Vector3( 12, 12, 10 ) : new Vector3( 10, 10, 8 );

		// Standalone IED box is a dynamic physical prop (mass=20; weapon_traitor_ied.lua:370)
		if ( isIed )
		{
			var rb = go.AddComponent<Rigidbody>();
			rb.MassOverride = 20f;
		}

		var pe = go.AddComponent<ZPlacedExplosive>();
		pe.WeaponId = weaponId ?? "";
		pe.Attacker = attacker;
		pe._spawnedAt = Time.Now;
		pe._armedAt = Time.Now + 3f;
		// Claymore spawns remote-clacker ONLY until ActivateSensor() / E is pressed (ent_claymore/init.lua)
		pe.MotionSensorEnabled = false;

		// NetworkSpawn BEFORE ApplyMountedModel so FixMissingMaterials never leaks Material.CreateCopy pre-spawn (#447 #12)
		go.NetworkSpawn( true, null );
		if ( !pe._modelApplied )
		{
			string mountPath = isIed
				? "mount://gmod/models/props_junk/cardboard_jox004a.mdl.vmdl"
				: ZGModContent.ResolveWeaponDropModelPath( weaponId );
			Color fallbackTint = weaponId == "weapon_claymore" ? new Color( 0.25f, 0.38f, 0.22f ) : new Color( 0.8f, 0.2f, 0.16f );
			ZBlastUtil.ApplyMountedModel( mr, mountPath, ZModels.Dynamite, fallbackTint, mountedScale: isIed ? 0.65f : 1.0f, fallbackScale: isIed ? 0.4f : 0.55f );
			pe._modelApplied = true;
		}

		// Authentic per-explosive plant audio broadcast
		var hub = ZBallisticsAudioHub.GetOrCreate( scene );
		if ( weaponId == "weapon_claymore" )
			hub?.BroadcastMountedPoolRpc( pos, "toolbox", 0.65f, Game.Random.Float( 0.95f, 1.05f ), 1200f );
		else if ( isIed )
			hub?.BroadcastMountedSoundRpc( pos, "mount://gmod/sound/snd_jack_hmcd_bombrig.wav.vsnd", ZSounds.BombBeep, 0.65f, 1f, 1200f );
		else
			hub?.BroadcastSound3DRpc( pos, ZSounds.BombBeep, 0.65f, 1f );

		return go;
	}

	/// <summary>Rigs an existing dynamic physics prop with a hidden IED (weapon_traitor_ied.lua:109-160).</summary>
	public static GameObject SpawnRigged( Scene scene, GameObject targetProp, ZIedPayloadKind payload, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() || !targetProp.IsValid() ) return null;
		var go = new GameObject( true, "Placed_weapon_traitor_ied_rigged" );
		go.Parent = targetProp;
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		go.Tags.Add( "effect" );

		var pe = go.AddComponent<ZPlacedExplosive>();
		pe.WeaponId = "weapon_traitor_ied";
		pe.IedPayload = payload;
		pe.RiggedTarget = targetProp;
		pe.Attacker = attacker;
		pe._spawnedAt = Time.Now;
		pe._armedAt = Time.Now + 2f;
		pe._modelApplied = true;
		go.NetworkSpawn( true, null );

		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedSoundRpc( targetProp.WorldPosition, "mount://gmod/sound/snd_jack_hmcd_bombrig.wav.vsnd", ZSounds.BombBeep, 0.65f, 1f, 1200f );
		return go;
	}

	/// <summary>Enables Claymore motion trigger sensor when player presses E on a placed Claymore (ent_claymore/init.lua:41).</summary>
	public bool ActivateSensor( ZPlayer activator = null )
	{
		if ( !Networking.IsHost || _detonated || WeaponId != "weapon_claymore" ) return false;
		if ( MotionSensorEnabled ) return false;
		MotionSensorEnabled = true;
		IsArmed = true;
		_armedAt = Time.Now + 0.5f;
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedPoolRpc( WorldPosition, "toolbox", 0.7f, Game.Random.Float( 0.96f, 1.05f ), 1200f );
		activator?.ChatNotice( "Claymore motion sensor armed.", ZNotifyTone.Warn );
		return true;
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _detonated ) return;
		// BreachCharge does NOT prematurely detonate from bullets (ent_hg_breachcharge/init.lua)
		if ( WeaponId == "weapon_breachcharge" ) return;
		if ( damage.Damage >= 2f )
			TriggerDetonate( damage.Attacker, instant: true );
	}

	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _detonated || WeaponId != "weapon_claymore" ) return;
		// Hard-surface claymores knock over on physics impact Speed > 80 (ent_claymore/init.lua)
		float spd = MathF.Max( MathF.Abs( collision.Contact.NormalSpeed ), collision.Contact.Speed.Length );
		if ( spd > 80f && GetComponent<Rigidbody>() is null )
		{
			var rb = GameObject.AddComponent<Rigidbody>();
			rb.MassOverride = 2.5f;
			rb.Velocity = collision.Contact.Normal * 40f + Vector3.Up * 25f;
			rb.AngularVelocity = Vector3.Random * 6f;
		}
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || _detonated ) return;

		// Delayed detonation (IED 0.6s Nokia ringtone, Claymore 0.5s clacker)
		if ( _pendingDetonateAt > 0f )
		{
			if ( Time.Now >= _pendingDetonateAt )
				ExecuteDetonate( _pendingDetonator );
			return;
		}

		// BreachCharge exact timing (ent_hg_breachcharge/init.lua:13-41): 3s silent -> 3 slow pings (3.0s) -> 4 fast pings (0.2s) -> boom (~9.8s)
		if ( WeaponId == "weapon_breachcharge" )
		{
			if ( Time.Now < _armedAt ) return;
			if ( Time.Now >= _nextBeep )
			{
				_breachTicks++;
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/npc/turret_floor/ping.wav.vsnd", ZSounds.BombBeep, 0.78f, 1f, 1600f );
				if ( _breachTicks >= 7 )
				{
					ExecuteDetonate( Attacker );
					return;
				}
				_nextBeep = Time.Now + (_breachTicks >= 3 ? 0.2f : 3.0f);
			}
			return;
		}

		// SLAM 3s arming beeps (ent_hg_slam/shared.lua:39: buttons/button24.wav pitch 1.0 + 0.25*elapsed)
		if ( WeaponId == "weapon_hg_slam" )
		{
			if ( Time.Now < _armedAt )
			{
				if ( Time.Now >= _nextBeep )
				{
					float elapsed = MathF.Max( Time.Now - _spawnedAt, 0f );
					_nextBeep = Time.Now + 0.55f;
					ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button24.wav.vsnd", ZSounds.BombBeep, 0.6f, 1.0f + 0.25f * elapsed, 1100f );
				}
				return;
			}
			if ( !IsArmed )
			{
				IsArmed = true;
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button24.wav.vsnd", ZSounds.BombBeep, 0.75f, 1.75f, 1200f );
			}

			// Exact 700 HU tripwire beam (no extra 2s owner grace after 3s safety)
			var start = WorldPosition + WorldRotation.Forward * 3f;
			var tr = Scene.Trace.Ray( start, start + WorldRotation.Forward * 700f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( tr.Hit && (IsTripTarget( tr.GameObject ) || (tr.Body is not null && tr.Body.Velocity.LengthSquared > 100f)) )
				ExecuteDetonate( Attacker );
			return;
		}

		// Claymore: ONLY scans 5-ray 60 deg fan @ 700u if MotionSensorEnabled was turned on via E!
		if ( WeaponId == "weapon_claymore" && MotionSensorEnabled && Time.Now >= _armedAt )
		{
			var start = WorldPosition + WorldRotation.Forward * 3f;
			for ( int ray = -2; ray <= 2; ray++ )
			{
				var rayDir = (WorldRotation * Rotation.FromYaw( ray * 15f )).Forward;
				var tr = Scene.Trace.Ray( start, start + rayDir * 700f )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( tr.Hit && IsTripTarget( tr.GameObject ) )
				{
					ExecuteDetonate( Attacker );
					return;
				}
			}
		}
	}

	private static bool IsTripTarget( GameObject go )
	{
		if ( !go.IsValid() ) return false;
		var ply = go.GetComponentInParent<ZPlayer>();
		if ( ply.IsValid() && ply.Organism.IsValid() && ply.Organism.Alive ) return true;
		var bridge = go.GetComponentInParent<ZRagdollBridge>();
		return bridge.IsValid() && bridge.OwnerPlayer.IsValid() && bridge.OwnerPlayer.Organism?.Alive == true;
	}

	public void TriggerDetonate( GameObject detonator = null, bool instant = false, float delayOverride = -1f )
	{
		if ( !Networking.IsHost || _detonated ) return;
		var who = detonator ?? Attacker;

		if ( !instant && _pendingDetonateAt <= 0f )
		{
			if ( WeaponId == "weapon_traitor_ied" )
			{
				// Play Nokia ringtone on the planted IED for 0.6s before boom (weapon_traitor_ied.lua:473)
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/nokia.mp3.vsnd", ZSounds.BombBeep, 0.9f, 1f, 1800f );
				_pendingDetonator = who;
				_pendingDetonateAt = Time.Now + (delayOverride >= 0f ? delayOverride : 0.6f);
				return;
			}
			if ( WeaponId == "weapon_claymore" )
			{
				// Clacker 0.5s delay + mp5k_boltback.wav (weapon_claymore.lua:156)
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/weapons/tfa_ins2/mp5a4/mp5k_boltback.wav.vsnd", ZSounds.SafetyClick, 0.7f, 1f, 1000f );
				_pendingDetonator = who;
				_pendingDetonateAt = Time.Now + (delayOverride >= 0f ? delayOverride : 0.5f);
				return;
			}
		}

		ExecuteDetonate( who );
	}

	private void ExecuteDetonate( GameObject detonator )
	{
		if ( _detonated ) return;
		_detonated = true;
		var pos = WorldPosition;
		var fwd = WorldRotation.Forward;
		var who = detonator ?? Attacker;

		if ( WeaponId == "weapon_claymore" )
		{
			// Exact ent_claymore/init.lua: 680u blast, 65 dmg, 1365u concussion, 700 pellets @ 10 dmg, Force 2, pen 50..100, ±30° yaw, -12°..+2° pitch
			ZBlastUtil.Detonate(
				Scene, pos, 680f, 65f, 700, who, WeaponId,
				ignite: false, coneDir: fwd, coneHalfDeg: 30f, shrapnelDmg: 10f, shrapnelPen: 50f, ignoreEntity: GameObject,
				concussionRadiusOverride: 1365f, conePitchMin: -12f, conePitchMax: 2f, shrapnelForce: 2f, shrapnelPenMax: 100f );
		}
		else if ( WeaponId == "weapon_hg_slam" )
		{
			// Exact ent_hg_slam/init.lua: 157u blast (3m), 70 dmg, 120 EFP penetrators @ 450 dmg, pen 50..100, force 350
			ZBlastUtil.Detonate(
				Scene, pos, 157f, 70f, 120, who, WeaponId,
				ignite: false, coneDir: fwd, coneHalfDeg: 14f, shrapnelDmg: 450f, shrapnelPen: 50f, ignoreEntity: GameObject,
				shrapnelForce: 350f, shrapnelPenMax: 100f );
		}
		else if ( WeaponId == "weapon_breachcharge" )
		{
			// Exact ent_hg_breachcharge/init.lua:66-144: doors within 75u (measured to door center), 150u/50 Blast + 600u/55 DMG_BUCKSHOT radial wave
			if ( ZDoor.All.Count > 0 )
			{
				var brDoors = new List<ZDoor>( ZDoor.All );
				for ( int di = 0; di < brDoors.Count; di++ )
				{
					var door = brDoors[di];
					if ( door.IsValid() && door.Scene == Scene && !door.IsBroken && door.GetDoorCenter().Distance( pos ) <= 75f )
						door.BlastOpen( (door.GetDoorCenter() - pos).Normal );
				}
			}
			ZBlastUtil.Detonate(
				Scene, pos, 150f, 50f, 0, who, WeaponId,
				ignite: false, ignoreEntity: GameObject, concussionRadiusOverride: 300f );

			var breachOrigin = pos + Vector3.Up * 6f;
			var brPlayers = ZPlayer.GetAllInScene( Scene );
			var brSnap = brPlayers.Count > 0 ? new List<ZPlayer>( brPlayers ) : null;
			if ( brSnap is not null )
			for ( int pi = 0; pi < brSnap.Count; pi++ )
			{
				var ply = brSnap[pi];
				if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
				var tPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : (ply.WorldPosition + Vector3.Up * 34f);
				float d = tPos.Distance( pos );
				if ( d > 600f ) continue;
				var losTr = Scene.Trace.Ray( breachOrigin, tPos )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( losTr.Hit && !(losTr.Surface?.ResourceName?.ToLowerInvariant().Contains( "glass" ) ?? false) ) continue;
				float frac = Math.Clamp( 1f - d / 600f, 0f, 1f );
				var pDir = (tPos - pos).LengthSquared > 0.01f ? (tPos - pos).Normal : Vector3.Up;
				ply.Organism.ApplyDamage( new ZDamageRequest
				{
					Amount = 55f * frac,
					Type = ZDamageType.Buckshot,
					Position = tPos,
					Origin = pos,
					Direction = pDir,
					Force = pDir * (600f * frac),
					Penetration = 4f,
					BlastDistance = MathF.Max( d, 12f ),
					HitGroup = ZHitGroup.Chest,
					Attacker = who,
					WeaponId = WeaponId
				} );
			}
		}
		else if ( WeaponId == "weapon_traitor_ied" )
		{
			// Exact weapon_traitor_ied.lua:249,304-311: 630u (12m) blast, 35 dmg, 525u concussion (1.5x); metal shrapnel 480 @ 350 dmg / pen 4 / force 0.5; fire barrel spawns radial fires
			int shrap = IedPayload == ZIedPayloadKind.Shrapnel ? 480 : 0;
			bool fire = IedPayload == ZIedPayloadKind.Fire;
			ZBlastUtil.Detonate(
				Scene, pos, 630f, 35f, shrap, who, WeaponId,
				ignite: fire, shrapnelDmg: 350f, shrapnelPen: 4f, ignoreEntity: GameObject,
				concussionRadiusOverride: 525f, shrapnelForce: 0.5f, concussionScale: 1.5f );
			if ( fire )
			{
				for ( int fi = 0; fi < 4; fi++ )
				{
					float ang = (fi / 4f) * MathF.PI * 2f + Game.Random.Float( -0.35f, 0.35f );
					float rad = Game.Random.Float( 36f, 100f );
					ZFireZone.Spawn( Scene, pos + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 12f ), Game.Random.Float( 14f, 18f ), who );
				}
			}
			if ( RiggedTarget.IsValid() && !RiggedTarget.Tags.Has( "player" ) )
				RiggedTarget.Destroy();
		}
		else
		{
			ZBlastUtil.Detonate( Scene, pos, 420f, 140f, 400, who, WeaponId, ignite: false, ignoreEntity: GameObject );
		}

		GameObject.Destroy();
	}
}

public sealed partial class ZRpgRocket
{
	public static void Spawn( Scene scene, Vector3 pos, Vector3 dir, GameObject attacker, string weaponId )
	{
		if ( !Networking.IsHost || !scene.IsValid() || dir.LengthSquared < 0.0001f ) return;
		var fwd = dir.Normal;

		// Authentic 1% motor misfire (Osejka; projectile_base.lua:60)
		if ( Game.Random.Int( 1, 100 ) == 1 )
		{
			ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedSoundRpc( pos, "mount://gmod/sound/weapons/pistol/pistol_empty.wav.vsnd", ZSounds.DryFire, 0.8f, 0.9f, 1100f );
			var attackerPlyM = attacker.IsValid() ? attacker.GetComponent<ZPlayer>() : null;
			attackerPlyM?.ChatNotice( "Rocket motor misfired!", ZNotifyTone.Warn );
			ZWorldPickup.SpawnAmmo( scene, "RPG-7 Projectile", 1, pos + fwd * 14f, fwd * 220f );
			return;
		}

		// Authentic lethal RPG-7 backblast danger cone (weapon_hg_rpg.lua:118-135: dot >= 0.8, 128u, 4000 Burn + 400 Club)
		if ( weaponId == "weapon_hg_rpg" )
			ApplyBackblast( scene, pos, -fwd, attacker, weaponId );

		var go = new GameObject( true, "ZRpgRocket" );
		go.Tags.Add( "projectile" );
		go.WorldPosition = pos + fwd * 8f;
		go.WorldRotation = ZBallistics.SafeLookAt( fwd );

		var mr = go.AddComponent<ModelRenderer>();
		var r = go.AddComponent<ZRpgRocket>();
		r.WeaponId = weaponId ?? "weapon_hg_rpg";
		var attackerPly = attacker.IsValid() ? attacker.GetComponent<ZPlayer>() : null;
		var ownerVel = attackerPly.IsValid() ? attackerPly.GetVelocity() : Vector3.Zero;
		// Exact rpg_projectile.lua:12 initial velocity = 5249 + ownerVel
		r.Velocity = fwd * 5249f + ownerVel;
		r.Attacker = attacker;
		r._startPos = go.WorldPosition;
		r._bornAt = Time.Now;

		// NetworkSpawn BEFORE ApplyMountedModel (#447 #12)
		go.NetworkSpawn( true, null );
		if ( !r._modelApplied )
		{
			string mountPath = weaponId == "weapon_hg_rebelrpg"
				? "mount://gmod/models/weapons/tfa_hl2r/w_missile_launch.mdl.vmdl"
				: "mount://gmod/models/weapons/tfa_ins2/w_rpg7_projectile.mdl.vmdl";
			ZBlastUtil.ApplyMountedModel( mr, mountPath, ZModels.Missile, Color.White );
			r._modelApplied = true;
		}
	}

	private static void ApplyBackblast( Scene scene, Vector3 muzzlePos, Vector3 backDir, GameObject attacker, string weaponId )
	{
		var blastPos = muzzlePos + backDir * 24f;
		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastFlameSplashRpc( blastPos, ZBallistics.SafeLookAt( backDir ), 1.25f, 0.65f, true );
		ZBloodSystem.IgniteGasNear( scene, blastPos, 96f, attacker );

		var bbPlayers = ZPlayer.GetAllInScene( scene );
		var bbSnap = bbPlayers.Count > 0 ? new List<ZPlayer>( bbPlayers ) : null;
		if ( bbSnap is not null )
		for ( int pi = 0; pi < bbSnap.Count; pi++ )
		{
			var ply = bbSnap[pi];
			if ( !ply.IsValid() || ply.GameObject == attacker || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			var pPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : ply.GetEyeTransform().Position;
			var delta = pPos - muzzlePos;
			float dist = delta.Length;
			if ( dist > 128f || dist < 1f ) continue;
			if ( Vector3.Dot( backDir, delta / dist ) < 0.8f ) continue;

			var los = scene.Trace.Ray( muzzlePos, pPos )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( los.Hit ) continue;

			ply.Organism.BurnUntil = MathF.Max( ply.Organism.BurnUntil, Time.Now + 8f );
			ply.Organism.ApplyDamage( new ZDamageRequest
			{
				Amount = 4000f,
				Type = ZDamageType.Burn,
				Position = pPos,
				Origin = muzzlePos,
				Direction = backDir,
				Attacker = attacker,
				WeaponId = weaponId
			} );
			ply.Organism.ApplyDamage( new ZDamageRequest
			{
				Amount = 400f,
				Type = ZDamageType.Club,
				Position = pPos,
				Origin = muzzlePos,
				Direction = backDir,
				Force = backDir * 22000f,
				HitGroup = ZHitGroup.Chest,
				Attacker = attacker,
				WeaponId = weaponId
			} );
			ply.Fake?.EnterFake( involuntary: true, extraImpulse: backDir * 650f + Vector3.Up * 150f );
		}
	}

	private void Server_OnFixedUpdate()
	{
		if ( !Networking.IsHost || _detonated ) return;
		float dt = Time.Delta;
		float age = Time.Now - _bornAt;

		// Check 7m (367.43 HU) safety arming distance (rpg_projectile.lua:36-50)
		if ( !_safetyArmed && WorldPosition.Distance( _startPos ) >= SafetyArmDistance )
		{
			_safetyArmed = true;
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button16.wav.vsnd", ZSounds.SafetyClick, 0.35f, 1.5f, 900f );
		}

		// 0.4s rocket motor thrust then 600 HU/s^2 gravity drop after 0.2s (rpg_projectile.lua)
		if ( age <= 0.4f && Velocity.LengthSquared > 1f )
			Velocity += Velocity.Normal * 2600f * dt;
		if ( age > 0.2f )
			Velocity += Vector3.Down * 600f * dt;

		var next = WorldPosition + Velocity * dt;
		var trace = Scene.Trace.Ray( WorldPosition, next )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "effect", "trigger", "pickup", "projectile" );

		if ( Attacker.IsValid() )
		{
			trace = trace.IgnoreGameObjectHierarchy( Attacker );
			var attackerPly = Attacker.GetComponent<ZPlayer>();
			if ( attackerPly.IsValid() && attackerPly.Fake.IsValid() && attackerPly.Fake.RagdollObject.IsValid() )
				trace = trace.IgnoreGameObjectHierarchy( attackerPly.Fake.RagdollObject );
		}

		var tr = trace.Run();
		if ( tr.Hit || age > 6f )
		{
			_detonated = true;
			bool softSurface = tr.Hit && ZBlastUtil.IsSoftSurface( tr.Surface );
			var impactDir = Velocity.LengthSquared > 1f ? Velocity.Normal : WorldRotation.Forward;

			// Before 7m safety distance -> unexploded dud (rpg_projectile.lua:152-228)
			if ( tr.Hit && !_safetyArmed )
			{
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( tr.HitPosition, "mount://gmod/sound/weapons/pistol/pistol_empty.wav.vsnd", ZSounds.ImpactMetal, 0.75f, 1f, 1200f );
				if ( softSurface )
					ZUnexplodedRocket.Spawn( Scene, tr.HitPosition + tr.Normal * 3f, ZBallistics.SafeLookAt( impactDir ), WeaponId, Attacker, isLiveDud: false );
				else
					ZWorldPickup.SpawnAmmo( Scene, "RPG-7 Projectile", 1, tr.HitPosition + tr.Normal * 6f, Vector3.Reflect( Velocity * 0.25f, tr.Normal ) );
				CleanupClientEffects();
				GameObject.Destroy();
				return;
			}

			// Armed soft-surface impact has 5% live-dud chance (rpg_projectile.lua:163-205)
			if ( tr.Hit && softSurface && Game.Random.Int( 1, 100 ) <= 5 )
			{
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( tr.HitPosition, "mount://gmod/sound/weapons/pistol/pistol_empty.wav.vsnd", ZSounds.ImpactConcrete, 0.8f, 1f, 1200f );
				ZUnexplodedRocket.Spawn( Scene, tr.HitPosition + tr.Normal * 3f, ZBallistics.SafeLookAt( impactDir ), WeaponId, Attacker, isLiveDud: true );
				CleanupClientEffects();
				GameObject.Destroy();
				return;
			}

			// Exact armed detonation: 367.4 HU (7m), 200 dmg, 1200 shrapnel @ 40 dmg / pen 8 / force 20, 551u concussion (projectile_base.lua:168,254-256)
			var detPos = tr.Hit ? (tr.HitPosition + tr.Normal * 6f) : next;
			WorldPosition = detPos;
			ZBlastUtil.Detonate( Scene, detPos, SafetyArmDistance, 200f, 1200, Attacker, WeaponId, ignite: false, shrapnelDmg: 40f, shrapnelPen: 8f, ignoreEntity: GameObject, concussionRadiusOverride: 551f, shrapnelForce: 20f );
			CleanupClientEffects();
			GameObject.Destroy();
			return;
		}

		WorldPosition = next;
		if ( Velocity.LengthSquared > 1f )
			WorldRotation = ZBallistics.SafeLookAt( Velocity.Normal );
	}
}

/// <summary>
/// Embedded unexploded RPG-7 dud (rpg_projectile.lua:171-337):
/// Safe deactivated duds recover 1 RPG round on E; live 5% duds detonate on >=10 dmg or run a 6s 50/50 extraction on E twice!

public sealed partial class ZUnexplodedRocket
{
	public static GameObject Spawn( Scene scene, Vector3 pos, Rotation rot, string weaponId, GameObject attacker, bool isLiveDud )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "ZUnexplodedRocket" );
		go.Tags.Add( "solid" );
		go.WorldTransform = new Transform( pos, rot, 1f );

		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 24, 6, 6 );

		var d = go.AddComponent<ZUnexplodedRocket>();
		d.WeaponId = weaponId ?? "weapon_hg_rpg";
		d.IsLiveDud = isLiveDud;
		d.Attacker = attacker;
		go.NetworkSpawn( true, null );
		if ( !d._modelApplied )
		{
			string mountPath = weaponId == "weapon_hg_rebelrpg"
				? "mount://gmod/models/weapons/tfa_hl2r/w_missile_launch.mdl.vmdl"
				: "mount://gmod/models/weapons/tfa_ins2/w_rpg7_projectile.mdl.vmdl";
			ZBlastUtil.ApplyMountedModel( mr, mountPath, ZModels.Missile, Color.White );
			d._modelApplied = true;
		}
		return go;
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _detonated || !IsLiveDud ) return;
		if ( damage.Damage >= 10f )
			DetonateDud( damage.Attacker ?? Attacker );
	}

	public bool TryInteract( ZPlayer ply )
	{
		if ( !Networking.IsHost || _detonated || !ply.IsValid() || !ply.Inventory.IsValid() ) return false;
		if ( ply.WorldPosition.Distance( WorldPosition ) > 100f ) return false;

		if ( !IsLiveDud )
		{
			ply.Inventory.AddAmmo( "RPG-7 Projectile", 1 );
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.GunFoley, 0.6f, 1f );
			GameObject.Destroy();
			return true;
		}

		if ( !_warned )
		{
			_warned = true;
			ply.Notify( DoubtPhrases[Game.Random.Int( 0, DoubtPhrases.Length - 1 )], ZNotifyTone.Warn, 3.5f );
			return true;
		}

		if ( !_extracting )
		{
			_extracting = true;
			_extractor = ply;
			_extractStep = 0;
			_nextExtractTick = Time.Now + 1f;
			ply.ChatNotice( "In progress", ZNotifyTone.Neutral );
		}
		return true;
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || _detonated || !_extracting ) return;
		if ( !_extractor.IsValid() || !_extractor.Organism.IsValid() || !_extractor.Organism.Alive || _extractor.WorldPosition.Distance( WorldPosition ) > 100f )
		{
			_extracting = false;
			_extractor = null;
			return;
		}
		if ( Time.Now < _nextExtractTick ) return;
		_nextExtractTick = Time.Now + 1f;
		_extractStep++;
		_extractor.ChatNotice( "In progress" + new string( '.', _extractStep ), ZNotifyTone.Neutral );

		if ( _extractStep >= 6 )
		{
			_extracting = false;
			if ( Game.Random.Int( 1, 2 ) == 1 )
			{
				DetonateDud( _extractor.GameObject );
			}
			else
			{
				_extractor.Notify( ReliefPhrases[Game.Random.Int( 0, ReliefPhrases.Length - 1 )], ZNotifyTone.Good, 3.5f );
				_extractor.Inventory?.AddAmmo( "RPG-7 Projectile", 1 );
				GameObject.Destroy();
			}
		}
	}

	private void DetonateDud( GameObject who )
	{
		if ( _detonated ) return;
		_detonated = true;
		IsLiveDud = false;
		ZBlastUtil.Detonate( Scene, WorldPosition + Vector3.Up * 4f, 367.4f, 200f, 1200, who, WeaponId, ignite: false, shrapnelDmg: 40f, shrapnelPen: 8f, ignoreEntity: GameObject, concussionRadiusOverride: 551f, shrapnelForce: 20f );
		GameObject.Destroy();
	}
}

public sealed partial class ZFireZone
{
	public static void Spawn( Scene scene, Vector3 pos, float duration, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;

		var existingFires = GetAllInScene( scene );
		if ( existingFires.Count >= MaxFireZones )
		{
			var active = new List<ZFireZone>( existingFires );
			active.Sort( ( a, b ) => a._bornAt.CompareTo( b._bornAt ) );
			int excess = active.Count - (MaxFireZones - 1);
			for ( int i = 0; i < excess; i++ )
			{
				active[i].CleanupClientEffects();
				active[i].GameObject.Destroy();
			}
		}

		var tr = scene.Trace.Ray( pos + Vector3.Up * 16f, pos + Vector3.Down * 200f )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
			.Run();
		var ground = tr.Hit ? tr.HitPosition : pos;

		var go = new GameObject( true, "ZFireZone" );
		go.Tags.Add( "effect" );
		go.WorldPosition = ground;
		var f = go.AddComponent<ZFireZone>();
		f.Duration = MathF.Max( duration, 1f );
		f._bornAt = Time.Now;
		f._life = f.Duration;
		f.EndAt = Time.Now + f.Duration;
		f.Attacker = attacker;
		go.NetworkSpawn( true, null );

		ZBloodSystem.IgniteGasNear( scene, ground, 72f, attacker );
	}

	public void Extinguish( float amount )
	{
		if ( !Networking.IsHost ) return;
		_life -= amount;
		EndAt = Time.Now + MathF.Max( _life, 0f );
		if ( _life <= 0f )
		{
			CleanupClientEffects();
			GameObject.Destroy();
		}
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		_life -= Time.Delta;
		if ( _life <= 0f )
		{
			CleanupClientEffects();
			GameObject.Destroy();
			return;
		}
		if ( Time.Now < _nextDmg ) return;
		_nextDmg = Time.Now + 0.5f;

		var fireOrigin = WorldPosition + Vector3.Up * 12f;
		var burnPlayers = ZPlayer.GetAllInScene( Scene );
		for ( int pi = 0; pi < burnPlayers.Count; pi++ )
		{
			var ply = burnPlayers[pi];
			if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			var plyPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : ply.WorldPosition;
			if ( plyPos.DistanceSquared( WorldPosition ) < 62f * 62f )
			{
				// Solid-wall LOS guard so Molotov/fire pools never burn players through walls
				var fireLos = Scene.Trace.Ray( fireOrigin, plyPos + Vector3.Up * 18f )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( fireLos.Hit ) continue;
				ply.Organism.BurnUntil = MathF.Max( ply.Organism.BurnUntil, Time.Now + 4f );
				ply.Organism.ApplyDamage( new ZDamageRequest { Amount = 12f, Type = ZDamageType.Burn, Position = plyPos, Origin = WorldPosition, Attacker = Attacker, WeaponId = "fire" } );
			}
		}

		// Cook off nearby explosive barrels / fuel canisters (sv_explosives.lua:349-351, isBurn = true)
		if ( ZExplosiveProp.All.Count > 0 )
		{
			var epSnap = new List<ZExplosiveProp>( ZExplosiveProp.All );
			for ( int ei = 0; ei < epSnap.Count; ei++ )
			{
				var ep = epSnap[ei];
				if ( ep.IsValid() && ep.Scene == Scene && ep.WorldPosition.DistanceSquared( WorldPosition ) < 68f * 68f )
					ep.TakeHit( 5f, Attacker, isBurn: true );
			}
		}

		// Burn nearby wooden doors
		if ( ZDoor.All.Count > 0 )
		{
			var doorSnap = new List<ZDoor>( ZDoor.All );
			for ( int di = 0; di < doorSnap.Count; di++ )
			{
				var door = doorSnap[di];
				if ( !door.IsValid() || door.Scene != Scene || door.IsBroken || door.IsMetal ) continue;
				var dc = door.GetDoorCenter();
				if ( dc.DistanceSquared( WorldPosition ) < 64f * 64f )
					door.DamageDoor( 14f, Attacker, (dc - WorldPosition).Normal, launchSpeed: 85f );
			}
		}

		// Damage nearby breakable loot crates/boxes
		foreach ( var lp in Scene.GetAllComponents<ZLootProp>().ToArray() )
		{
			if ( !lp.IsValid() || lp.IsBroken || lp.PropMaxHealth <= 0f ) continue;
			if ( lp.WorldPosition.DistanceSquared( WorldPosition ) < 62f * 62f )
				lp.TakeDamage( 12f, Attacker?.GetComponent<ZPlayer>() );
		}
	}
}

public sealed partial class ZSmokeCloud
{
	public static void Spawn( Scene scene, Vector3 pos, float duration )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;

		if ( All.Count >= MaxSmokeClouds )
		{
			var active = new List<ZSmokeCloud>( All.Count );
			foreach ( var sc in All )
				if ( sc.IsValid() && sc.Scene == scene ) active.Add( sc );
			if ( active.Count >= MaxSmokeClouds )
			{
				active.Sort( ( a, b ) => a._bornAt.CompareTo( b._bornAt ) );
				int excess = active.Count - (MaxSmokeClouds - 1);
				for ( int i = 0; i < excess; i++ )
				{
					active[i].CleanupClientEffects();
					active[i].GameObject.Destroy();
				}
			}
		}

		var tr = scene.Trace.Ray( pos + Vector3.Up * 8f, pos + Vector3.Down * 120f )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
			.Run();
		var ground = tr.Hit ? tr.HitPosition + Vector3.Up * 4f : pos;

		var go = new GameObject( true, "ZSmokeCloud" );
		go.Tags.Add( "effect" );
		go.WorldPosition = ground;
		var s = go.AddComponent<ZSmokeCloud>();
		s._bornAt = Time.Now;
		s.EndAt = Time.Now + duration;
		go.NetworkSpawn( true, null );

		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastSound3DRpc( ground, ZSounds.SmokeHiss, 0.7f, 1f );
	}

	private void Server_OnUpdate()
	{
		if ( Networking.IsHost && Time.Now >= EndAt )
		{
			CleanupClientEffects();
			GameObject.Destroy();
			return;
		}
		if ( !Application.IsDedicatedServer )
		{
			if ( EndAt > 0f && Time.Now >= EndAt - 0.08f )
				CleanupClientEffects();
			else
				_hissLoop = ZBallisticsAudioHub.EnsureClientLoop( _hissLoop, "mount://gmod/sound/snds_jack_gmod/flareburn.wav.vsnd", ZSounds.SmokeHiss, WorldPosition, 0.45f, 1f, 1500f );
		}
	}
}

public sealed partial class ZCyanideCloud
{
	private struct GasPocket
	{
		public Vector3 Pos;
		public Vector3 Vel;
		public float ExpireAt;
	}

	private const int TotalPockets = 30;

	private float _spawnedAt;
	private float _armAt;
	private float _nextTick;
	private int _gasTick;
	private int _spawnedPockets;
	private readonly List<GasPocket> _pockets = new( TotalPockets );
	public GameObject Attacker { get; set; }
	public static void Spawn( Scene scene, Vector3 pos, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;
		var go = new GameObject( true, "ZCyanideCloud" );
		go.Tags.Add( "pickup" );
		go.Tags.Add( "ragdoll_pass" );
		go.WorldPosition = pos;

		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 4.2f, 4.2f, 3.0f );
		col.Friction = 0.85f;
		col.Elasticity = 0.05f;
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 1f;
		rb.LinearDamping = 1.8f;
		rb.AngularDamping = 3.0f;

		var c = go.AddComponent<ZCyanideCloud>();
		c._spawnedAt = Time.Now;
		c._armAt = Time.Now + 10f;
		c.Attacker = attacker;
		go.NetworkSpawn( true, null );
		if ( !c._modelApplied )
		{
			ZBlastUtil.ApplyMountedModel( mr, "mount://gmod/models/jordfood/jtun.mdl.vmdl", ZModels.ColaCan, new Color( 0.22f, 0.34f, 0.26f ) );
			c._modelApplied = true;
		}

		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedSoundRpc( pos, "mount://gmod/sound/physics/metal/soda_can_impact_hard2.wav.vsnd", ZSounds.ImpactMetal, 0.55f, 1.1f, 900f );
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Time.Now < _armAt || Time.Now < _nextTick ) return;
		_nextTick = Time.Now + 1f;

		if ( ZBlastUtil.IsPositionInWater( Scene, WorldPosition ) )
		{
			IsReleasing = false;
			return;
		}

		if ( !IsReleasing )
			IsReleasing = true;

		// Exact ent_hg_cyanide_canister/init.lua:28-88: spawn 1 drifting/bouncing gas pocket every 3s up to 30 pockets (60s life each)
		_gasTick++;
		if ( _spawnedPockets < TotalPockets && (_gasTick % 3) == 1 )
		{
			_spawnedPockets++;
			_pockets.Add( new GasPocket
			{
				Pos = WorldPosition + Vector3.Up * 8f,
				Vel = new Vector3( Game.Random.Float( -12f, 12f ), Game.Random.Float( -12f, 12f ), Game.Random.Float( -2f, 6f ) ),
				ExpireAt = Time.Now + 60f
			} );
		}

		if ( _spawnedPockets >= TotalPockets && _pockets.Count == 0 )
		{
			IsReleasing = false;
			GameObject.Destroy();
			return;
		}

		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = _pockets.Count - 1; i >= 0; i-- )
		{
			var pkt = _pockets[i];
			if ( Time.Now >= pkt.ExpireAt )
			{
				_pockets.RemoveAt( i );
				continue;
			}

			// Gravity sink (-0.25/tick) & damped solid wall bounce
			pkt.Vel = new Vector3( pkt.Vel.x, pkt.Vel.y, pkt.Vel.z - 0.25f );
			var stepTr = Scene.Trace.Ray( pkt.Pos, pkt.Pos + pkt.Vel )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile", "debris" )
				.Run();

			if ( stepTr.Hit )
			{
				pkt.Pos = stepTr.HitPosition + stepTr.Normal * 1.5f;
				pkt.Vel = Vector3.Reflect( pkt.Vel, stepTr.Normal ) * 0.8f;
			}
			else
			{
				pkt.Pos += pkt.Vel;
			}
			_pockets[i] = pkt;

			// 76u pocket radius checking closest body point (with head LOS retry) + ChemistResistance HUD drain
			foreach ( var ply in players )
			{
				if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Poison3Start > 0f ) continue;
				if ( ply.Organism.HoldingBreath || (ply.Armor?.BlocksGas ?? false) || ply.PlayerClass == ZPlayerClassId.Combine ) continue;

				Vector3 pLow, pMid, pHead;
				if ( ply.Fake?.IsFaked == true )
				{
					pLow = ply.Fake.GetPelvisPosition();
					pMid = pLow;
					pHead = ply.TryGetBoneWorld( "ValveBiped.Bip01_Head1", out var fhTx, out _ ) ? fhTx.Position : (pLow + Vector3.Up * 12f);
				}
				else
				{
					pLow = ply.WorldPosition + Vector3.Up * 14f;
					pMid = ply.WorldPosition + Vector3.Up * 36f;
					pHead = ply.WorldPosition + Vector3.Up * 58f;
				}

				Vector3 bestPt = pMid;
				float bestDistSq = pMid.DistanceSquared( pkt.Pos );
				float dLowSq = pLow.DistanceSquared( pkt.Pos );
				if ( dLowSq < bestDistSq ) { bestDistSq = dLowSq; bestPt = pLow; }
				float dHeadSq = pHead.DistanceSquared( pkt.Pos );
				if ( dHeadSq < bestDistSq ) { bestDistSq = dHeadSq; bestPt = pHead; }

				if ( bestDistSq > 76f * 76f ) continue;

				var los = Scene.Trace.Ray( pkt.Pos, bestPt )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile", "debris" )
					.Run();
				if ( los.Hit && bestPt != pHead )
				{
					var losHead = Scene.Trace.Ray( pkt.Pos, pHead )
						.IgnoreGameObjectHierarchy( GameObject )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile", "debris" )
						.Run();
					if ( losHead.Hit ) continue;
				}
				else if ( los.Hit )
				{
					continue;
				}

				if ( Game.Random.Int( 1, 2 ) != 1 ) continue;

				if ( ply.PlayerData?.TraitorSubRole == ZTraitorSubRole.Chemist )
				{
					ply.Organism.ChemistResistance = MathF.Max( 0f, ply.Organism.ChemistResistance - 0.10f );
					if ( ply.Organism.ChemistResistance > 0.001f ) continue;
				}

				ply.Organism.Poison3Start = Time.Now;
			}
		}
	}
}

/// <summary>
/// Iconic Z-City Counter-Strike bomb with custom Mastermind 6-digit PIN keypad (bomb/init.lua &amp; bomb/shared.lua):
/// Carryable dynamic prop before plant, BombSite A/B enforcement in CStrike, Terrorist code view, saved disarm addtime,
/// snd_jack_chargecapacitor countdown + 5% wtfboom, blinking red LED, and broadcast audio.

public sealed partial class ZBombEntity
{
	private static readonly HashSet<ZBombEntity> _allBombs = new();

	private string _secretCode = "735560";
	private float _nextBeep;
	private float _ledOffAt;
	private bool _wtfPlayed;
	private ZPlayer _botCarrier;
	private ZPlayer _botDefuser;
	private float _botDefuseProgress;
	private float _botNextDefuseBeep;

	public ZPlayer BotCarrier => _botCarrier.IsValid() ? _botCarrier : null;
	public ZPlayer BotDefuser => _botDefuser.IsValid() ? _botDefuser : null;

	protected override void OnEnabled()
	{
		if ( Networking.IsHost )
			_allBombs.Add( this );
	}

	protected override void OnDisabled()
	{
		_allBombs.Remove( this );
	}

	protected override void OnDestroy()
	{
		_allBombs.Remove( this );
		_botCarrier = null;
		_botDefuser = null;
	}

	public static ZBombEntity FindActiveInScene( Scene scene )
	{
		if ( !scene.IsValid() ) return null;
		_allBombs.RemoveWhere( static b => !b.IsValid() || b._exploded || b.IsDefused );
		foreach ( var b in _allBombs )
		{
			if ( b.IsValid() && b.Scene == scene && !b._exploded && !b.IsDefused )
				return b;
		}
		return null;
	}

	public static void ReleaseBotCarrier( ZPlayer ply )
	{
		if ( !Networking.IsHost || !ply.IsValid() ) return;
		_allBombs.RemoveWhere( static b => !b.IsValid() );
		foreach ( var b in _allBombs )
		{
			if ( !b.IsValid() ) continue;
			if ( b._botCarrier == ply )
			{
				b._botCarrier = null;
				if ( !b.IsPlanted && !b.IsDefused && !b._exploded )
				{
					var rb = b.GetComponent<Rigidbody>();
					if ( rb.IsValid() )
					{
						rb.MotionEnabled = true;
						rb.Velocity = Vector3.Zero;
					}
				}
			}
			if ( b._botDefuser == ply )
			{
				b._botDefuser = null;
				b._botDefuseProgress = 0f;
			}
		}
	}

	private static bool IsValidBombActor( ZPlayer ply )
	{
		return ply.IsValid()
			&& ply.Organism.IsValid()
			&& ply.Organism.Alive
			&& !ply.Organism.Otrub
			&& !(ply.Fake.IsValid() && ply.Fake.IsFaked);
	}

	public bool BotCarryStep( ZPlayer carrier )
	{
		if ( !Networking.IsHost || IsPlanted || IsDefused || _exploded || !IsValidBombActor( carrier ) )
			return false;

		if ( _botCarrier.IsValid() && _botCarrier != carrier && IsValidBombActor( _botCarrier ) )
			return false;

		_botCarrier = carrier;
		var rb = GetComponent<Rigidbody>();
		if ( rb.IsValid() )
		{
			rb.MotionEnabled = false;
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
		}
		var yawRot = Rotation.FromYaw( carrier.SyncedEyeAngles.yaw );
		WorldPosition = carrier.WorldPosition + yawRot.Forward * 14f + yawRot.Right * 6f + Vector3.Up * 30f;
		WorldRotation = yawRot;
		return true;
	}

	public bool BotPlant( ZPlayer planter )
	{
		if ( !Networking.IsHost || IsPlanted || IsDefused || _exploded || !IsValidBombActor( planter ) )
			return false;

		if ( !IsInBombSite() ) return false;

		_botCarrier = null;
		_botDefuser = null;
		_botDefuseProgress = 0f;
		_secretCode = Game.Random.Int( 100000, 999999 ).ToString();
		IsPlanted = true;
		_wtfPlayed = false;
		KnownMask = "******";
		float rem = MathF.Max( BombFuseDuration - _elapsedBeforeDisarm, 5f );
		ExplodeAt = Time.Now + rem;

		var rb = GetComponent<Rigidbody>();
		if ( rb.IsValid() )
		{
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
			rb.MotionEnabled = false;
		}
		var snapTr = Scene.Trace.Ray( planter.WorldPosition + Vector3.Up * 18f, planter.WorldPosition + Vector3.Down * 120f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
			.Run();
		WorldPosition = snapTr.Hit ? snapTr.HitPosition + Vector3.Up * 3f : planter.WorldPosition + Vector3.Up * 3f;

		var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
		hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/snd_jack_chargecapacitor.wav.vsnd", ZSounds.BombBeep, 1f, 1f, 2000f );
		ZGameManager.Current?.BroadcastAnnouncement( "THE BOMB HAS BEEN PLANTED!", ZNotifyTone.Danger );
		ZBotController.ReportSoundEvent( Scene, WorldPosition, 1800f, ZBotSoundKind.BombBeep, planter );
		return true;
	}

	public bool BotDefuseStep( ZPlayer defuser, float dt )
	{
		if ( !Networking.IsHost || !IsPlanted || IsDefused || _exploded || !IsValidBombActor( defuser ) )
			return false;

		if ( _botDefuser != defuser )
		{
			if ( _botDefuser.IsValid() && IsValidBombActor( _botDefuser ) && _botDefuser.WorldPosition.DistanceSquared( WorldPosition ) <= 95f * 95f )
				return false;
			_botDefuser = defuser;
			_botDefuseProgress = 0f;
			_botNextDefuseBeep = Time.Now + 0.5f;
		}

		var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
		if ( Time.Now >= _botNextDefuseBeep )
		{
			_botNextDefuseBeep = Time.Now + 1.1f;
			hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button15.wav.vsnd", ZSounds.UiPress, 0.55f, Game.Random.Float( 0.94f, 1.08f ), 700f );
		}

		_botDefuseProgress += Math.Clamp( dt, 0f, 0.2f );
		if ( _botDefuseProgress < 6.5f ) return true;

		_botDefuser = null;
		_botDefuseProgress = 0f;
		_elapsedBeforeDisarm = Math.Clamp( BombFuseDuration - TimeRemaining, 0f, BombFuseDuration - 5f );
		IsPlanted = false;
		LedOn = false;
		KnownMask = _secretCode;

		var rb = GetComponent<Rigidbody>();
		if ( rb.IsValid() )
			rb.MotionEnabled = true;

		hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button15.wav.vsnd", ZSounds.UiPress, 0.9f, 1f, 1400f );
		hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/doors/latchunlocked1.wav.vsnd", ZSounds.SafetyClick, 0.8f, 1f, 1200f );

		if ( ZGameManager.Current?.ModeId == ZGameModeId.CStrike )
		{
			IsDefused = true;
			ZGameManager.Current.BroadcastAnnouncement( "BOMB DEFUSED! Counter-Terrorists win!", ZNotifyTone.Good );
			ZGameManager.Current.ForceEndRound( "Counter-Terrorists (Bomb Defused)", ZTeam.Police );
		}
		return true;
	}

	public static ZBombEntity Spawn( Scene scene, Vector3 pos )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;

		var tr = scene.Trace.Ray( pos + Vector3.Up * 16f, pos + Vector3.Down * 200f )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
			.Run();
		var ground = tr.Hit ? tr.HitPosition + Vector3.Up * 5f : pos + Vector3.Up * 6f;

		var go = new GameObject( true, "ZBomb" );
		go.Tags.Add( "solid" );
		go.WorldPosition = ground;
		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 14, 14, 10 );
		// Carryable dynamic prop before plant (bomb/init.lua:15-20)
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 10f;
		var b = go.AddComponent<ZBombEntity>();
		go.NetworkSpawn( true, null );
		_allBombs.Add( b );
		if ( !b._modelApplied )
		{
			ZBlastUtil.ApplyMountedModel( mr, "mount://gmod/models/jmod/explosives/bombs/c4/w_c4_planted.mdl.vmdl", ZModels.Dynamite, new Color( 0.85f, 0.15f, 0.12f ) );
			b._modelApplied = true;
		}
		return b;
	}

	private bool IsInBombSite()
	{
		var gm = ZGameManager.Current;
		if ( !gm.IsValid() || gm.ModeId != ZGameModeId.CStrike ) return true;
		var sites = Scene.GetAllComponents<ZSpawnPoint>()
			.Where( s => s.IsValid() && s.Active && (s.Kind == ZSpawnKind.BombSiteA || s.Kind == ZSpawnKind.BombSiteB) )
			.ToArray();
		if ( sites.Length == 0 ) return true;
		return sites.Any( s => s.WorldPosition.Distance( WorldPosition ) <= 300f );
	}

	private ZPlayer FindCallerPlayer()
	{
		var caller = Rpc.Caller;
		if ( caller is null ) return null;
		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var p = players[i];
			if ( p.IsValid() && p.Network.Owner == caller ) return p;
		}
		return null;
	}

	/// <summary>Optional interact helper: Terrorists pressing E on a planted bomb see the code instead of defusing (bomb/init.lua:161-166).</summary>
	public bool HandleInteract( ZPlayer ply )
	{
		if ( !Networking.IsHost || !ply.IsValid() ) return false;
		if ( IsPlanted && ZGameManager.Current?.ModeId == ZGameModeId.CStrike && ply.Team == ZTeam.Terrorist )
		{
			ply.ChatNotice( $"The bomb's code is: {_secretCode}", ZNotifyTone.Warn, silent: false );
			return true;
		}
		return false;
	}

	private void Server_SubmitCode( string code )
	{
		if ( _exploded || IsDefused || string.IsNullOrEmpty( code ) ) return;
		// Supports authentic 6-digit PINs (and tolerates 4-digit submissions for transition compatibility)
		int expectedLen = IsPlanted ? _secretCode.Length : (code.Length == 4 ? 4 : 6);
		if ( code.Length != expectedLen ) return;
		for ( int i = 0; i < code.Length; i++ )
			if ( code[i] < '0' || code[i] > '9' ) return;

		var callerPly = FindCallerPlayer();
		if ( callerPly.IsValid() && (!callerPly.Organism.IsValid() || !callerPly.Organism.Alive || callerPly.Organism.Otrub) )
			return;

		var hub = ZBallisticsAudioHub.GetOrCreate( Scene );

		if ( !IsPlanted )
		{
			if ( !IsInBombSite() )
			{
				callerPly?.ChatNotice( "The bomb must be planted on site!", ZNotifyTone.Warn );
				hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button10.wav.vsnd", ZSounds.UiDeny, 0.85f, 1f, 900f );
				return;
			}

			_secretCode = code;
			IsPlanted = true;
			_wtfPlayed = false;
			KnownMask = new string( '*', _secretCode.Length );
			float rem = MathF.Max( BombFuseDuration - _elapsedBeforeDisarm, 5f );
			ExplodeAt = Time.Now + rem;

			// Freeze & snap cleanly to floor on plant (bomb/init.lua:134-152)
			var rb = GetComponent<Rigidbody>();
			if ( rb.IsValid() )
			{
				rb.Velocity = Vector3.Zero;
				rb.AngularVelocity = Vector3.Zero;
				rb.MotionEnabled = false;
			}
			var snapTr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8f, WorldPosition + Vector3.Down * 200f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( snapTr.Hit )
				WorldPosition = snapTr.HitPosition + Vector3.Up * 3f;

			callerPly?.ChatNotice( $"The bomb's code is: {_secretCode}", ZNotifyTone.Warn, silent: false );
			hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/snd_jack_chargecapacitor.wav.vsnd", ZSounds.BombBeep, 1f, 1f, 2000f );
			ZGameManager.Current?.BroadcastAnnouncement( "THE BOMB HAS BEEN PLANTED!", ZNotifyTone.Danger );
			return;
		}

		if ( code == _secretCode )
		{
			_elapsedBeforeDisarm = Math.Clamp( BombFuseDuration - TimeRemaining, 0f, BombFuseDuration - 5f );
			IsPlanted = false;
			LedOn = false;
			KnownMask = _secretCode;

			// Unfreeze on disarm (bomb/init.lua:101-104)
			var rb = GetComponent<Rigidbody>();
			if ( rb.IsValid() )
				rb.MotionEnabled = true;

			hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button15.wav.vsnd", ZSounds.UiPress, 0.9f, 1f, 1400f );
			hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/doors/latchunlocked1.wav.vsnd", ZSounds.SafetyClick, 0.8f, 1f, 1200f );

			if ( ZGameManager.Current?.ModeId == ZGameModeId.CStrike )
			{
				IsDefused = true;
				ZGameManager.Current.BroadcastAnnouncement( "BOMB DEFUSED! Counter-Terrorists win!", ZNotifyTone.Good );
				ZGameManager.Current.ForceEndRound( "Counter-Terrorists (Bomb Defused)", ZTeam.Police );
			}
			else
			{
				callerPly?.ChatNotice( "The bomb has been disarmed.", ZNotifyTone.Good, silent: false );
			}
		}
		else
		{
			var mask = (!string.IsNullOrEmpty( KnownMask ) && KnownMask.Length == _secretCode.Length) ? KnownMask : new string( '*', _secretCode.Length );
			var chars = mask.ToCharArray();
			for ( int i = 0; i < _secretCode.Length; i++ )
				if ( code[i] == _secretCode[i] ) chars[i] = _secretCode[i];
			KnownMask = new string( chars );
			hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/buttons/button10.wav.vsnd", ZSounds.UiDeny, 0.9f, 1f, 1400f );
		}
	}
	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _botCarrier is not null )
		{
			if ( !IsValidBombActor( _botCarrier ) || IsPlanted || IsDefused || _exploded )
			{
				_botCarrier = null;
				if ( !IsPlanted && !IsDefused && !_exploded )
				{
					var rb = GetComponent<Rigidbody>();
					if ( rb.IsValid() )
					{
						rb.MotionEnabled = true;
						rb.Velocity = Vector3.Zero;
					}
				}
			}
			else
			{
				var yawRot = Rotation.FromYaw( _botCarrier.SyncedEyeAngles.yaw );
				WorldPosition = _botCarrier.WorldPosition + yawRot.Forward * 14f + yawRot.Right * 6f + Vector3.Up * 30f;
				WorldRotation = yawRot;
			}
		}
		if ( _botDefuser is not null && (!IsValidBombActor( _botDefuser ) || !IsPlanted || IsDefused || _exploded || _botDefuser.WorldPosition.DistanceSquared( WorldPosition ) > 110f * 110f) )
		{
			_botDefuser = null;
			_botDefuseProgress = 0f;
		}
		if ( !IsPlanted || IsDefused || _exploded ) return;
		float rem = TimeRemaining;

		if ( LedOn && Time.Now >= _ledOffAt )
			LedOn = false;

		// Iconic 5% wtfboom easter egg at <= 1.5s (bomb/init.lua:190-194)
		if ( rem <= 1.5f && rem > 0f && !_wtfPlayed )
		{
			_wtfPlayed = true;
			if ( Game.Random.Int( 1, 100 ) <= 5 )
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/snds_jack_gmod/wtfboom.mp3.vsnd", ZSounds.BombBeep, 1f, 1f, 2600f );
		}

		if ( Time.Now >= _nextBeep )
		{
			float beep = Math.Clamp( rem / BombFuseDuration, 0.05f, 1.0f );
			_nextBeep = Time.Now + beep;
			LedOn = true;
			_ledOffAt = Time.Now + MathF.Min( beep * 0.4f, 0.14f );

			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc(
				WorldPosition, "mount://gmod/sound/snd_jack_chargecapacitor.wav.vsnd", ZSounds.BombBeep,
				0.92f, 1f + (1f - rem / BombFuseDuration) * 0.35f, 2400f );
			ZBotController.ReportSoundEvent( Scene, WorldPosition, 1800f, ZBotSoundKind.BombBeep, null );

			// Exact bomb/init.lua:199-204 rising fear & adrenaline tension near ticking C4
			float tensionRad = MathF.Min( 32f / MathF.Max( beep, 0.05f ), 600f );
			float tensionRadSq = tensionRad * tensionRad;
			var tensionPlayers = ZPlayer.GetAllInScene( Scene );
			for ( int pi = 0; pi < tensionPlayers.Count; pi++ )
			{
				var ply = tensionPlayers[pi];
				if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) continue;
				if ( ply.WorldPosition.DistanceSquared( WorldPosition ) <= tensionRadSq )
				{
					ply.Organism.AddNaturalAdrenaline( MathF.Min( 0.02f / beep, 0.35f ) );
					ply.Organism.FearAdd = MathF.Min( ply.Organism.FearAdd + MathF.Min( 0.02f / beep, 0.25f ), 1f );
				}
			}
		}

		if ( rem <= 0f )
		{
			_exploded = true;
			IsPlanted = false;
			LedOn = false;
			// Exact bomb/init.lua:185 -> sv_explosives.lua:53-57: massive 1200u C4 blast + radial vFire fireball scatter
			var bPos = WorldPosition;
			ZBlastUtil.Detonate( Scene, bPos, 1200f, 450f, 480, null, "bomb", ignite: true, shrapnelDmg: 120f, shrapnelPen: 12f, ignoreEntity: GameObject );
			for ( int fi = 0; fi < 8; fi++ )
			{
				float ang = (fi / 8f) * MathF.PI * 2f + Game.Random.Float( -0.3f, 0.3f );
				float rad = Game.Random.Float( 60f, 240f );
				ZFireZone.Spawn( Scene, bPos + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 14f ), Game.Random.Float( 18f, 24f ), null );
			}
			if ( ZGameManager.Current?.ModeId == ZGameModeId.CStrike )
				ZGameManager.Current.ForceEndRound( "Terrorists (Target Destroyed)", ZTeam.Terrorist );
			GameObject.Destroy();
		}
	}
}


public sealed partial class ZThrownSpoon
{
	public static GameObject Spawn( Scene scene, Vector3 pos, Vector3 vel, string weaponId = "" )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "ZThrownSpoon" );
		go.Tags.Add( "debris" );
		go.WorldPosition = pos;

		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 3, 1.5f, 1.5f );
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 0.1f;
		rb.Velocity = vel;
		rb.AngularVelocity = Vector3.Random * 18f;

		var s = go.AddComponent<ZThrownSpoon>();
		s.WeaponId = weaponId ?? "";
		s._expireAt = Time.Now + 15f;
		go.NetworkSpawn( true, null );
		return go;
	}

	private void Server_OnUpdate()
	{
		if ( Networking.IsHost && Time.Now >= _expireAt )
			GameObject.Destroy();
	}
}

/// <summary>
/// Tossed burning matchstick (weapon_matches.lua + BoxCollider physics):
/// Ignites gas leaks, fuel barrels, players, corpses, wooden doors, crates, and flammable surfaces — never spawns concrete bonfires.
/// </summary>
public sealed partial class ZMatchEntity
{
	public static bool IsFlammableSurface( string resourceName )
	{
		if ( string.IsNullOrEmpty( resourceName ) ) return false;
		string s = resourceName.ToLowerInvariant();
		return s.Contains( "wood" ) || s.Contains( "cardboard" ) || s.Contains( "paper" )
			|| s.Contains( "carpet" ) || s.Contains( "cloth" ) || s.Contains( "fabric" )
			|| s.Contains( "foliage" ) || s.Contains( "grass" ) || s.Contains( "hay" )
			|| s.Contains( "straw" ) || s.Contains( "plastic" ) || s.Contains( "rubber" )
			|| s.Contains( "upholstery" );
	}

	public static GameObject Spawn( Scene scene, Vector3 pos, Vector3 vel, GameObject attacker, float burnDuration = 6.0f, bool playStrikeSound = false )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "ZMatchEntity" );
		go.Tags.Add( "pickup" );
		go.Tags.Add( "ragdoll_pass" );

		var initRot = vel.LengthSquared > 1f ? ZBallistics.SafeLookAt( vel.Normal ) : Rotation.Identity;
		go.WorldTransform = new Transform( pos, initRot, 1f );

		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 4.6f, 1.4f, 1.2f );
		col.Friction = 0.85f;
		col.Elasticity = 0.08f;

		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 0.35f;
		rb.LinearDamping = 0.85f;
		rb.AngularDamping = 2.8f;
		rb.Velocity = vel;
		rb.AngularVelocity = initRot.Left * 7f + Vector3.Random * 2.5f;

		var m = go.AddComponent<ZMatchEntity>();
		m.Attacker = attacker;
		m.IsLit = true;
		m._spawnedAt = Time.Now;
		m._litUntil = Time.Now + Math.Clamp( burnDuration, 1.5f, 12f );
		m._despawnAt = m._litUntil + 4.5f;
		m._nextIgniteTick = Time.Now;
		m._settledSince = -1f;
		go.NetworkSpawn( true, null );

		if ( playStrikeSound )
			ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedSoundRpc( pos, "mount://gmod/sound/f_firematch_strike.wav.vsnd", ZSounds.FireLoop, 0.65f, Game.Random.Float( 0.95f, 1.05f ), 900f );
		return go;
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Time.Now >= _despawnAt )
		{
			GameObject.Destroy();
			return;
		}

		float age = Time.Now - _spawnedAt;
		var rb = GetComponent<Rigidbody>();
		if ( age >= 0.20f && rb.IsValid() && rb.MotionEnabled )
		{
			var floorTr = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 3.0f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			float spd = rb.Velocity.Length;
			if ( floorTr.Hit && spd < 45f )
			{
				rb.Velocity *= MathF.Exp( -6f * Time.Delta );
				rb.AngularVelocity *= MathF.Exp( -8f * Time.Delta );
			}
			if ( floorTr.Hit && spd < 22f )
			{
				if ( _settledSince < 0f ) _settledSince = Time.Now;
			}
			else
			{
				_settledSince = -1f;
			}
		}

		if ( !IsLit ) return;

		if ( ZBlastUtil.IsPositionInWater( Scene, WorldPosition ) )
		{
			IsLit = false;
			_despawnAt = MathF.Min( _despawnAt, Time.Now + 1.5f );
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.SmokeHiss, 0.35f, 1.35f );
			return;
		}

		if ( Time.Now >= _litUntil )
		{
			IsLit = false;
			return;
		}

		if ( Time.Now < _nextIgniteTick ) return;
		_nextIgniteTick = Time.Now + 0.20f;

		// 1. Ignite leaked gas pools
		ZBloodSystem.IgniteGasNear( Scene, WorldPosition, 56f, Attacker );

		// 2. Cook off nearby fuel barrels / explosive props
		if ( ZExplosiveProp.All.Count > 0 )
		{
			var epSnap = new List<ZExplosiveProp>( ZExplosiveProp.All );
			for ( int ei = 0; ei < epSnap.Count; ei++ )
			{
				var ep = epSnap[ei];
				if ( ep.IsValid() && ep.Scene == Scene && ep.WorldPosition.DistanceSquared( WorldPosition ) <= 54f * 54f )
					ep.TakeHit( 16f, Attacker, isBurn: true );
			}
		}

		// 3. Direct contact with living players / faked ragdolls
		if ( age >= 0.22f )
		{
			var players = ZPlayer.GetAllInScene( Scene );
			for ( int pi = 0; pi < players.Count; pi++ )
			{
				var ply = players[pi];
				if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
				var plyPos = ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisPosition() : ply.WorldPosition;
				if ( plyPos.DistanceSquared( WorldPosition ) > 24f * 24f ) continue;
				var los = Scene.Trace.Ray( WorldPosition + Vector3.Up * 2f, plyPos + Vector3.Up * 12f )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" ).Run();
				if ( los.Hit ) continue;
				ply.Organism.BurnUntil = MathF.Max( ply.Organism.BurnUntil, Time.Now + 3.5f );
				ply.Organism.ApplyDamage( new ZDamageRequest { Amount = 4f, Type = ZDamageType.Burn, Position = plyPos, Origin = WorldPosition, Attacker = Attacker, WeaponId = "weapon_matches" } );
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/ambient/fire/mtov_flame2.wav.vsnd", ZSounds.FireLoop, 0.45f, Game.Random.Float( 0.96f, 1.08f ), 1100f );
				IsLit = false;
				return;
			}
		}

		// 4. Settled ignition on corpses, wooden doors, loot crates, or flammable surfaces
		if ( _settledSince > 0f && Time.Now - _settledSince >= 0.45f )
		{
			foreach ( var corpse in Scene.GetAllComponents<ZCorpse>() )
			{
				if ( corpse.IsValid() && corpse.GetCenter().DistanceSquared( WorldPosition ) <= 26f * 26f )
				{
					ZFireZone.Spawn( Scene, WorldPosition, 9f, Attacker );
					IsLit = false;
					return;
				}
			}

			Vector3[] probeDirs = [Vector3.Down * 12f, Vector3.Forward * 14f, Vector3.Backward * 14f, Vector3.Left * 14f, Vector3.Right * 14f];
			for ( int di = 0; di < probeDirs.Length; di++ )
			{
				var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 2f, WorldPosition + Vector3.Up * 2f + probeDirs[di] )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				if ( !tr.Hit ) continue;
				var door = tr.GameObject?.GetComponentInParent<ZDoor>();
				if ( door.IsValid() && !door.IsMetal && !door.IsBroken )
				{
					ZFireZone.Spawn( Scene, tr.HitPosition, 11f, Attacker );
					IsLit = false;
					return;
				}
				var lp = tr.GameObject?.GetComponentInParent<ZLootProp>();
				if ( lp.IsValid() && !lp.IsBroken )
				{
					ZFireZone.Spawn( Scene, tr.HitPosition, 10f, Attacker );
					IsLit = false;
					return;
				}
				if ( IsFlammableSurface( tr.Surface?.ResourceName ) )
				{
					ZFireZone.Spawn( Scene, tr.HitPosition, 10f, Attacker );
					IsLit = false;
					return;
				}
			}
		}
	}
}


public sealed partial class ZDoorWedge
{
	public static GameObject Spawn( Scene scene, Vector3 pos, Rotation rot )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "ZDoorWedge" );
		go.Tags.Add( "solid" );
		go.WorldTransform = new Transform( pos, rot, 1f );

		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 10, 5, 4 );

		var w = go.AddComponent<ZDoorWedge>();
		foreach ( var door in ZDoor.All )
		{
			if ( door.IsValid() && door.Scene == scene && !door.IsBroken && door.GetDoorCenter().DistanceSquared( pos ) <= 65f * 65f )
			{
				door.SetExternalWedge( true );
				w._jammedDoors.Add( door );
			}
		}

		go.NetworkSpawn( true, null );
		if ( !w._modelApplied )
		{
			ZBlastUtil.ApplyMountedModel( mr, "mount://gmod/models/props_junk/wood_pallet001a_chunka1.mdl.vmdl", ZModels.WoodenCrate, new Color( 0.58f, 0.42f, 0.24f ), mountedScale: 1.0f, fallbackScale: 0.22f );
			w._modelApplied = true;
		}
		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastSound3DRpc( pos, ZSounds.ImpactWood, 0.7f, 1.05f );
		return go;
	}

	private void UnjamDoors()
	{
		foreach ( var door in _jammedDoors )
		{
			if ( !door.IsValid() || door.IsBroken ) continue;
			var center = door.GetDoorCenter();
			bool otherWedge = false;
			if ( Scene.IsValid() )
			{
				foreach ( var other in All )
				{
					if ( other.IsValid() && other != this && other.Scene == Scene && other.WorldPosition.DistanceSquared( center ) <= 65f * 65f )
					{
						otherWedge = true;
						break;
					}
				}
			}
			if ( !otherWedge )
				door.SetExternalWedge( false );
		}
		_jammedDoors.Clear();
	}

	public bool TryPickup( ZPlayer ply )
	{
		if ( !Networking.IsHost || !ply.IsValid() || !ply.Inventory.IsValid() ) return false;
		if ( ply.WorldPosition.Distance( WorldPosition ) > 100f ) return false;
		UnjamDoors();
		ply.Inventory.Give( "weapon_hg_jam", 0, equip: false );
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.GunFoley, 0.55f, 1f );
		GameObject.Destroy();
		return true;
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || damage.Damage < 4f ) return;
		if ( Game.Random.Int( 1, 5 ) == 1 )
		{
			UnjamDoors();
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.ImpactWood, 0.8f, 0.9f );
			ZWorldPickup.SpawnWeapon( Scene, ZWeaponItem.Create( "weapon_hg_jam" ), WorldPosition + Vector3.Up * 3f, Vector3.Up * 80f );
			GameObject.Destroy();
		}
	}
}

public sealed partial class ZMotionDetector
{
	public static GameObject Spawn( Scene scene, Vector3 pos, Rotation rot, GameObject owner )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "ZMotionDetector" );
		go.Tags.Add( "solid" );
		go.WorldTransform = new Transform( pos, rot, 1f );

		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 8, 8, 6 );

		var md = go.AddComponent<ZMotionDetector>();
		md.OwnerObj = owner;
		md._armAt = Time.Now + 1.5f;
		go.NetworkSpawn( true, null );
		if ( !md._modelApplied )
		{
			ZBlastUtil.ApplyMountedModel( mr, ZGModContent.ResolveWeaponDropModelPath( "weapon_hg_motiontracker" ), ZModels.Dynamite, new Color( 0.16f, 0.65f, 0.25f ), mountedScale: 1.0f, fallbackScale: 0.45f );
			md._modelApplied = true;
		}

		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedSoundRpc( pos, "mount://gmod/sound/buttons/button24.wav.vsnd", ZSounds.BombBeep, 0.6f, 1.2f, 1000f );
		return go;
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || damage.Damage < 2f ) return;
		var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
		hub?.BroadcastSparkBurstRpc( WorldPosition, Rotation.Identity, 0.7f, false, 0.55f );
		hub?.BroadcastSound3DRpc( WorldPosition, ZSounds.ImpactMetal, 0.75f, 1.1f );
		GameObject.Destroy();
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !IsArmed )
		{
			if ( Time.Now >= _armAt ) IsArmed = true;
			return;
		}
		if ( Time.Now < _nextAlarm ) return;

		var start = WorldPosition + WorldRotation.Forward * 3f;
		var hitTr = Scene.Trace.Ray( start, start + WorldRotation.Forward * 700f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "effect", "trigger", "pickup", "projectile" )
			.Run();
		if ( !hitTr.Hit ) return;

		var hitPly = hitTr.GameObject?.GetComponentInParent<ZPlayer>() ?? hitTr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( hitPly.IsValid() && hitPly.Organism?.Alive == true && hitPly.GameObject != OwnerObj )
		{
			_nextAlarm = Time.Now + 3.0f;
			var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
			hub?.BroadcastMountedSoundRpc( WorldPosition, "mount://gmod/sound/ambient/alarms/klaxon1.wav.vsnd", ZSounds.BombBeep, 0.85f, 1.0f, 2200f );
			hub?.BroadcastSparkBurstRpc( hitTr.HitPosition, Rotation.Identity, 0.65f, false, 0.55f );
			var ownerPly = OwnerObj.IsValid() ? OwnerObj.GetComponent<ZPlayer>() : null;
			ownerPly?.ChatNotice( $"Motion sensor triggered! ({hitPly.RpName})", ZNotifyTone.Warn, silent: false );
		}
	}
}


public sealed partial class ZBugbaitEntity
{
	public static GameObject Spawn( Scene scene, Vector3 pos, Vector3 vel )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "ZBugbaitEntity" );
		go.Tags.Add( "projectile" );
		go.WorldPosition = pos;

		var col = go.AddComponent<SphereCollider>();
		col.Radius = 3f;
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 3f;
		rb.Velocity = vel;
		rb.AngularVelocity = Vector3.Random * 10f;

		var b = go.AddComponent<ZBugbaitEntity>();
		b._spawnedAt = Time.Now;
		go.NetworkSpawn( true, null );
		return go;
	}

	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _shattered || Time.Now - _spawnedAt < 0.05f ) return;
		float spd = MathF.Max( MathF.Abs( collision.Contact.NormalSpeed ), collision.Contact.Speed.Length );
		if ( spd <= 120f ) return;
		_shattered = true;

		var p = collision.Contact.Point;
		var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
		hub?.BroadcastMountedPoolRpc( p, "bugbait", 0.85f, Game.Random.Float( 0.94f, 1.08f ), 1600f );
		hub?.BroadcastPuffVfxRpc( p, collision.Contact.Normal, new Color( 0.44f, 0.66f, 0.22f, 0.85f ), 1.2f, 1.3f );
		GameObject.Destroy();
	}

	private void Server_OnUpdate()
	{
		if ( Networking.IsHost && Time.Now - _spawnedAt > 25f )
			GameObject.Destroy();
	}
}


internal static class ZLodgingServerUtil
{
	public static void SwapTagsToLodged( GameObject go )
	{
		if ( !go.IsValid() ) return;
		go.Tags.Remove( "projectile" );
		go.Tags.Remove( "debris" );
		go.Tags.Remove( "solid" );
		go.Tags.Add( "pickup" );
		go.Tags.Add( "ragdoll_pass" );
	}

	public static float MaxLocalBoneOffset( string boneName )
	{
		if ( string.IsNullOrEmpty( boneName ) ) return 7.0f;
		if ( boneName.Contains( "Head", StringComparison.OrdinalIgnoreCase ) || boneName.Contains( "Neck", StringComparison.OrdinalIgnoreCase ) )
			return 5.0f;
		if ( boneName.Contains( "Spine", StringComparison.OrdinalIgnoreCase ) || boneName.Contains( "Pelvis", StringComparison.OrdinalIgnoreCase ) )
			return 7.0f;
		return 4.5f;
	}

	public static (string BoneName, Vector3 LocalPos, Rotation LocalRot) ComputeBoneLodging( GameObject targetGo, Vector3 hitPos, Vector3 hitDir, Rotation impactRot, float embedPullback = 0f )
	{
		var safeDir = ZLodgingUtil.IsFinite( hitDir ) && hitDir.LengthSquared > 0.001f ? hitDir.Normal : Vector3.Forward;
		var embedPos = hitPos + safeDir * (1.4f - embedPullback);

		string bestBone = "ValveBiped.Bip01_Spine2";
		Transform bestTx = global::Transform.Zero;
		bool foundLive = false;
		float bestDistSq = float.MaxValue;

		var ply = targetGo.GetComponent<ZPlayer>() ?? targetGo.GetComponentInParent<ZPlayer>();
		if ( ply.IsValid() )
		{
			foreach ( var bn in ZLodgingUtil.CanonicalBones )
			{
				if ( ply.TryGetBoneWorld( bn, out var bTx, out _ ) && ZLodgingUtil.IsFinite( bTx.Position ) && ZLodgingUtil.IsFinite( bTx.Rotation ) )
				{
					float dSq = bTx.Position.DistanceSquared( hitPos );
					if ( dSq < bestDistSq )
					{
						bestDistSq = dSq;
						bestBone = bn;
						bestTx = bTx.WithScale( 1f );
					}
				}
			}
			// Only accept live bone transforms when reasonably close (avoids stale origin-0 bones on headless server!)
			if ( bestDistSq <= 40f * 40f )
			{
				foundLive = true;
			}
			else
			{
				// Analytical fallback for standing / faked players
				bestDistSq = float.MaxValue;
				foreach ( var bn in ZLodgingUtil.CanonicalBones )
				{
					var aTx = ZLodgingUtil.GetAnalyticalPlayerBoneTransform( ply, bn );
					float dSq = aTx.Position.DistanceSquared( hitPos );
					if ( dSq < bestDistSq )
					{
						bestDistSq = dSq;
						bestBone = bn;
						bestTx = aTx;
					}
				}
				foundLive = bestDistSq < float.MaxValue;
			}
		}
		else
		{
			var corpse = targetGo.GetComponent<ZCorpse>() ?? targetGo.GetComponentInParent<ZCorpse>();
			if ( corpse.IsValid() )
			{
				foreach ( var bn in ZLodgingUtil.CanonicalBones )
				{
					if ( corpse.TryGetLiveBoneWorld( bn, out var cTx ) && ZLodgingUtil.IsFinite( cTx.Position ) && ZLodgingUtil.IsFinite( cTx.Rotation ) )
					{
						float dSq = cTx.Position.DistanceSquared( hitPos );
						if ( dSq < bestDistSq )
						{
							bestDistSq = dSq;
							bestBone = bn;
							bestTx = cTx.WithScale( 1f );
							foundLive = true;
						}
					}
				}
				if ( !foundLive )
				{
					bestBone = "ValveBiped.Bip01_Pelvis";
					bestTx = new Transform( corpse.GetCenter(), corpse.WorldRotation, 1f );
					foundLive = true;
				}
			}
			else
			{
				// Dynamic prop or door: no bone name
				var propTx = targetGo.WorldTransform.WithScale( 1f );
				var pLocal = propTx.PointToLocal( embedPos );
				var pRot = propTx.Rotation.Inverse * impactRot;
				return ("", ZLodgingUtil.IsFinite( pLocal ) ? pLocal : Vector3.Zero, ZLodgingUtil.IsFinite( pRot ) ? pRot : Rotation.Identity);
			}
		}

		var localPos = bestTx.PointToLocal( embedPos );
		float maxOff = MaxLocalBoneOffset( bestBone ) + (embedPullback > 0.1f ? embedPullback : 0f);
		if ( !ZLodgingUtil.IsFinite( localPos ) ) localPos = Vector3.Zero;
		else if ( localPos.Length > maxOff ) localPos = localPos.Normal * maxOff;

		var localRot = bestTx.Rotation.Inverse * impactRot;
		if ( !ZLodgingUtil.IsFinite( localRot ) ) localRot = Rotation.Identity;
		return (bestBone, localPos, localRot);
	}

	public static void ApplyPullOutDamage( Scene scene, ZPlayer targetPly, Vector3 pos, Vector3 pullDir, GameObject puller, string weaponId )
	{
		if ( !targetPly.IsValid() || !targetPly.Organism.IsValid() || !targetPly.Organism.Alive ) return;
		var safeDir = ZLodgingUtil.IsFinite( pullDir ) && pullDir.LengthSquared > 0.001f ? pullDir.Normal : Vector3.Up;
		targetPly.Organism.ApplyDamage( new ZDamageRequest
		{
			Amount = 10f,
			Type = ZDamageType.Slash,
			Position = pos,
			Origin = pos - safeDir * 8f,
			Direction = safeDir,
			Force = safeDir * 120f,
			HitGroup = ZHitGroup.Chest,
			Attacker = puller,
			WeaponId = weaponId,
			Penetration = 1f,
			BleedMul = 1.5f,
			PainMul = 0.5f
		} );
		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastSound3DRpc( pos, ZSounds.ImpactFlesh, 0.72f, Game.Random.Float( 0.95f, 1.08f ) );
	}
}

public sealed partial class ZThrowableWeapon
{
	public static GameObject Spawn( Scene scene, string weaponId, Vector3 pos, Vector3 vel, Rotation rot, GameObject attacker, bool curarePoisoned = false, float baseDamage = 15f )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var def = ZWeaponDatabase.Get( weaponId );
		var go = new GameObject( true, $"Thrown_{weaponId}" );
		go.Tags.Add( "projectile" );
		go.WorldTransform = new Transform( pos, rot, 1f );

		var mr = go.AddComponent<ModelRenderer>();
		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 6, 6, 2 );
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 0.4f;
		rb.Velocity = vel;
		rb.AngularVelocity = rot.Up * 35f;

		var tw = go.AddComponent<ZThrowableWeapon>();
		tw.WeaponId = weaponId ?? "weapon_hg_shuriken";
		tw.CurarePoisoned = curarePoisoned;
		tw.BaseDamage = baseDamage;
		tw.Attacker = attacker;
		tw._spawnedAt = Time.Now;
		go.NetworkSpawn( true, null );
		if ( !tw._modelApplied )
		{
			ZBlastUtil.ApplyMountedModel( mr, ZGModContent.ResolveWeaponDropModelPath( weaponId ), def?.WorldModel ?? ZModels.W_Crowbar, Color.White );
			tw._modelApplied = true;
		}
		return go;
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || !IsLodged || LodgedTargetId == Guid.Empty ) return;
		var go = Scene?.Directory?.FindByGuid( LodgedTargetId );
		if ( !go.IsValid() || go.IsDestroyed )
		{
			// Target vanished without transferring to corpse: release back to physical drop so it never floats in mid-air
			IsLodged = false;
			LodgedTargetId = Guid.Empty;
			LodgedBoneName = "";
			var rb = GetComponent<Rigidbody>();
			if ( rb.IsValid() )
			{
				rb.MotionEnabled = true;
				rb.Velocity = Vector3.Zero;
				rb.AngularVelocity = Vector3.Zero;
			}
		}
	}

	private void LodgeIntoTarget( GameObject targetGo, Vector3 hitPos, Vector3 hitDir, Rotation impactRot, bool isStaticWorld )
	{
		if ( isStaticWorld || !targetGo.IsValid() || targetGo.IsDestroyed )
		{
			var safeDir = ZLodgingUtil.IsFinite( hitDir ) && hitDir.LengthSquared > 0.001f ? hitDir.Normal : Vector3.Forward;
			LodgedTargetId = Guid.Empty;
			LodgedBoneName = "";
			LodgedLocalPos = hitPos + safeDir * 1.2f;
			LodgedLocalRot = impactRot;
		}
		else
		{
			var (bn, lPos, lRot) = ZLodgingServerUtil.ComputeBoneLodging( targetGo, hitPos, hitDir, impactRot );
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
				w.IsLodged = false;
				w.LodgedTargetId = Guid.Empty;
				w.LodgedBoneName = "";
				var rb = w.GetComponent<Rigidbody>();
				if ( rb.IsValid() ) rb.MotionEnabled = true;
			}
		}
	}

	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || IsLodged || Time.Now - _spawnedAt < 0.04f ) return;
		var otherGo = collision.Other.GameObject;
		if ( Attacker.IsValid() && otherGo.IsValid() && otherGo.Root == Attacker.Root ) return;

		float spd = MathF.Max( MathF.Abs( collision.Contact.NormalSpeed ), collision.Contact.Speed.Length );
		if ( spd < 400f ) return;

		var hitPos = collision.Contact.Point;
		var rb = GetComponent<Rigidbody>();
		var velDir = rb.IsValid() && rb.Velocity.LengthSquared > 1f ? rb.Velocity.Normal : -collision.Contact.Normal;
		var impactRot = WorldRotation;

		var hitPly = otherGo?.GetComponentInParent<ZPlayer>() ?? otherGo?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( hitPly.IsValid() && hitPly.GameObject != Attacker && hitPly.Organism.IsValid() && hitPly.Organism.Alive )
		{
			// Exact ent_throwable/init.lua:46,55,59 & shared.lua:6: MaxSpeed = 1500, Penetration = 1, dmg * Clamp(speed / 1500, 0, 1)
			float scaledDmg = BaseDamage * Math.Clamp( spd / 1500f, 0f, 1f );
			var hitHg = ZHitGroup.Chest;
			if ( hitPly.Fake?.IsFaked != true )
			{
				float relZ = hitPos.z - hitPly.WorldPosition.z;
				float standH = hitPly.IsCrouching ? 44f : 72f;
				if ( relZ >= standH * 0.78f ) hitHg = ZHitGroup.Head;
				else if ( relZ < standH * 0.44f ) hitHg = Game.Random.Int( 0, 1 ) == 0 ? ZHitGroup.LeftLeg : ZHitGroup.RightLeg;
				else if ( relZ < standH * 0.60f ) hitHg = ZHitGroup.Stomach;
			}
			hitPly.Organism.ApplyDamage( new ZDamageRequest
			{
				Amount = scaledDmg,
				Type = ZDamageType.Slash,
				Position = hitPos,
				Origin = WorldPosition,
				Direction = -collision.Contact.Normal,
				Force = -collision.Contact.Normal * spd,
				Penetration = 1f,
				HitGroup = hitHg,
				Attacker = Attacker,
				WeaponId = WeaponId
			} );
			if ( CurarePoisoned && hitPly.Organism.Poison4Start <= 0f )
			{
				hitPly.Organism.Poison4Start = Time.Now;
				CurarePoisoned = false;
			}
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( hitPos, ZSounds.ImpactFlesh, 0.8f, 1f );
			LodgeIntoTarget( hitPly.GameObject, hitPos, velDir, impactRot, isStaticWorld: false );
			return;
		}

		var hitCorpse = otherGo?.GetComponentInParent<ZCorpse>();
		if ( hitCorpse.IsValid() )
		{
			ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( hitPos, ZSounds.ImpactFlesh, 0.72f, 0.96f );
			ZGameManager.Current?.BroadcastBloodImpact( hitPos, -velDir, velDir, BaseDamage );
			LodgeIntoTarget( hitCorpse.GameObject, hitPos, velDir, impactRot, isStaticWorld: false );
			return;
		}

		var hub = ZBallisticsAudioHub.GetOrCreate( Scene );
		hub?.BroadcastSound3DRpc( hitPos, ZSounds.ImpactMetal, 0.65f, 1.15f );
		hub?.BroadcastSparkBurstRpc( hitPos, ZBallistics.SafeLookAt( collision.Contact.Normal ), 0.45f, false, 0.4f );

		var hitDoor = otherGo?.GetComponentInParent<ZDoor>();
		if ( hitDoor.IsValid() )
		{
			LodgeIntoTarget( hitDoor.GameObject, hitPos, velDir, impactRot, isStaticWorld: false );
			return;
		}
		var otherRb = otherGo?.GetComponentInParent<Rigidbody>();
		if ( otherRb.IsValid() && otherRb.MotionEnabled )
		{
			LodgeIntoTarget( otherRb.GameObject, hitPos, velDir, impactRot, isStaticWorld: false );
			return;
		}

		LodgeIntoTarget( null, hitPos, velDir, impactRot, isStaticWorld: true );
	}

	public bool TryPickup( ZPlayer ply )
	{
		if ( !Networking.IsHost || !ply.IsValid() || !ply.Inventory.IsValid() ) return false;
		if ( ply.WorldPosition.Distance( WorldPosition ) > 105f ) return false;

		if ( IsLodged && LodgedTargetId != Guid.Empty )
		{
			var targetGo = Scene?.Directory?.FindByGuid( LodgedTargetId );
			var targetPly = targetGo?.GetComponent<ZPlayer>() ?? targetGo?.GetComponentInParent<ZPlayer>();
			if ( targetPly.IsValid() && targetPly.Organism.IsValid() && targetPly.Organism.Alive )
			{
				var pullDir = (ply.GetEyeTransform().Position - WorldPosition).Normal;
				ZLodgingServerUtil.ApplyPullOutDamage( Scene, targetPly, WorldPosition, pullDir, ply.GameObject, WeaponId );
			}
		}

		var item = ZWeaponItem.Create( WeaponId );
		item.CurarePoisoned = CurarePoisoned;
		ply.Inventory.Give( WeaponId, 0, equip: false, customItem: item );
		ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastSound3DRpc( WorldPosition, ZSounds.GunFoley, 0.55f, 1f );
		GameObject.Destroy();
		return true;
	}
}

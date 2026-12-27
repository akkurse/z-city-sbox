namespace ZCity;

public sealed partial class ZOrganism
{
	private static readonly ZHitGroup[] BlastDismemberGroups = [ ZHitGroup.LeftArm, ZHitGroup.RightArm, ZHitGroup.LeftLeg, ZHitGroup.RightLeg, ZHitGroup.Head ];
	private static readonly ZHitGroup[] LimbHitGroups = [ ZHitGroup.LeftArm, ZHitGroup.RightArm, ZHitGroup.LeftLeg, ZHitGroup.RightLeg ];
	private float _nextPainVocalTime;
	private readonly List<ZOrganRayHit> _organHitsBuf = new( 16 );
	private readonly HashSet<string> _organSeenKeys = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<string> _organHitLabels = new( 8 );
	public string LastHitOrgansSummary { get; private set; } = "";

	public void ApplyDamage( ZDamageRequest req )
	{
		if ( !Networking.IsHost || GodMode ) return;
		if ( !float.IsFinite( req.Amount ) || req.Amount <= 0f ) return;
		if ( req.Type.HasFlag( ZDamageType.Dissolve ) ) return;

		bool isBallistic = req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Buckshot ) || req.Type.HasFlag( ZDamageType.Sniper );
		bool isMeleeDismember = req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Club );
		if ( !Alive && !isBallistic && !req.Type.HasFlag( ZDamageType.Blast ) && !isMeleeDismember ) return;

		var ply = Player.IsValid() ? Player : null;
		if ( req.HitGroup == ZHitGroup.Generic && !string.IsNullOrEmpty( req.BoneName ) )
			ZMath.BoneToHitGroupName( req.BoneName, out req.HitGroup );
		if ( req.HitGroup == ZHitGroup.Generic )
			req.HitGroup = ZHitGroup.Chest;

		if ( !float.IsFinite( req.ShockMul ) || req.ShockMul <= 0f ) req.ShockMul = 1f;
		if ( !float.IsFinite( req.BleedMul ) || req.BleedMul <= 0f ) req.BleedMul = 1f;
		if ( !float.IsFinite( req.PainMul ) || req.PainMul <= 0f ) req.PainMul = 1f;
		if ( !float.IsFinite( req.ImmobilizationMul ) || req.ImmobilizationMul <= 0f ) req.ImmobilizationMul = 1f;
		if ( !float.IsFinite( req.BreakBoneMul ) || req.BreakBoneMul <= 0f ) req.BreakBoneMul = 1f;
		if ( !float.IsFinite( req.Penetration ) || req.Penetration <= 0f ) req.Penetration = req.Amount * 0.4f;
		if ( !float.IsFinite( req.BlastDistance ) || req.BlastDistance <= 0f ) req.BlastDistance = 24f;
		if ( !IsFinite( req.Position ) ) req.Position = GetVisualCenter();
		if ( !IsFinite( req.Force ) ) req.Force = Vector3.Zero;
		req.Direction = (IsFinite( req.Direction ) && req.Direction.LengthSquared > 0.0001f) ? req.Direction.Normal : Vector3.Forward;

		if ( req.Attacker.IsValid() && req.Attacker != GameObject )
		{
			LastAttacker = req.Attacker;
			LastAttackerWeapon = req.WeaponId;
		}

		// Record RP wound counters
		if ( isBallistic ) BulletWounds++;
		else if ( req.Type.HasFlag( ZDamageType.Slash ) ) { if ( req.FromBack || req.Amount >= 18f ) StabWounds++; else SlashWounds++; }
		else if ( req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Crush ) || req.Type.HasFlag( ZDamageType.Fall ) ) Bruises++;
		else if ( req.Type.HasFlag( ZDamageType.Burn ) ) Burns++;
		else if ( req.Type.HasFlag( ZDamageType.Blast ) ) ExplosionWounds++;

		// 1. Evaluate ballistic armor on hitgroup (include Sniper as ballistic for armor evaluation)
		bool blockedByArmor = false;
		float preArmorAmount = req.Amount;
		if ( ply?.Armor is not null && (isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Blast )) )
		{
			var armorType = req.Type.HasFlag( ZDamageType.Sniper ) ? (req.Type | ZDamageType.Bullet) : req.Type;
			var armorResult = ply.Armor.EvaluateHit( req.HitGroup, req.Penetration, armorType, req.Direction, out float dmgScale, out float forceScale, out float penScale, out bool helmetPunch, req.Position );
			if ( armorResult == ZArmorHitResult.Stopped )
			{
				blockedByArmor = true;
				isBallistic = false;
				req.Type = ZDamageType.Club;
				req.Amount *= dmgScale;
				req.Force *= forceScale;
				req.Penetration = 0.5f;
				BroadcastRandomOrgSound( MetalBulletImpacts, ZSounds.ImpactMetal, req.Position, 0.9f, 0.95f, 1.05f, 1800f );
				SpawnArmorSparksRpc( req.Position, -req.Direction );
			}
			else if ( armorResult == ZArmorHitResult.Penetrated )
			{
				req.Amount *= dmgScale;
				req.Force *= forceScale;
				req.Penetration *= penScale;
				BroadcastRandomOrgSound( MetalBulletImpacts, ZSounds.ImpactMetal, req.Position, 0.72f, 0.95f, 1.05f, 1600f );
			}

			if ( helmetPunch && Alive )
			{
				// Exact sh_equipment.lua:248-266 / sv_equipment.lua:235-253: pre-scaled spine3, ±30° punch, flashblind, shield SFX
				ApplyTinnitus( 3f );
				FlashBlindUntil = MathF.Max( FlashBlindUntil, Time.Now + 1.2f );
				Disorientation = Math.Min( Disorientation + 6f, 10f );
				Shock = Math.Min( Shock + Math.Clamp( preArmorAmount * 0.55f, 12f, 30f ), 70f );
				DamageBone( "spine3", (preArmorAmount / 100f) * Game.Random.Float( 0f, 0.1f ), 0.1f, true, 1f );
				BroadcastRandomOrgSound( ShieldHits, ZSounds.ImpactMetal, req.Position, 0.92f, 0.95f, 1.05f, 1800f );
				ply.AddCameraPunch( new Angles( Game.Random.Float( -30f, 30f ), Game.Random.Float( -30f, 30f ), Game.Random.Float( -30f, 30f ) ) * ZPlayer.VisualEffectStrengthMul );
			}
		}

		// Superfighter mode bypass (still emit impact blood VFX so hits feel visceral)
		if ( Superfighter && Alive )
		{
			if ( !blockedByArmor && !req.IsRubber && (isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Blast ) || (req.Type.HasFlag( ZDamageType.Club ) && req.Amount >= 10f)) )
				SpawnBloodImpactVfxRpc( req.Position, req.Direction, req.Amount );
			// Exact sv_input.lua:765-767,864: health -= dmg_before * 0.15 (dmg_before includes RagdollDamageBoneMul for DMG_BULLET)
			float sfDmg = req.Amount;
			if ( req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Sniper ) )
				sfDmg *= ZMath.RagdollDamageBoneMul( req.HitGroup );
			Health -= sfDmg * 0.15f;
			LastHitTime = Time.Now;
			if ( Health <= 0f )
			{
				LastDeathCause = "Overwhelming trauma";
				KillOrganism();
			}
			return;
		}

		// Unscaled damage drives anatomical organ trace & dismemberment stack (sv_input.lua:619, 765-767, 937)
		// Note: Backstab 2x is already applied in ZWeaponController.Combat (no duplicate 1.65x here).
		float rawAmount = req.Amount;
		float organDmg = rawAmount / 25f;
		bool wasAlive = Alive;
		LastHitForce = req.Direction * MathF.Max( rawAmount * 18f, 400f );

		bool gasBlocked = (ply?.Armor?.BlocksGas ?? false) || ply?.PlayerClass == ZPlayerClassId.Combine;
		if ( req.Type.HasFlag( ZDamageType.NerveGas ) && gasBlocked )
		{
			// Exact sv_input.lua:1241: dmgInfo:ScaleDamage(0) — zero health loss, fear, guilt, or music panic
			return;
		}

		// 2. Anatomical organ / bone penetration simulation (living targets only)
		if ( Alive )
		{
			if ( req.Type.HasFlag( ZDamageType.Blast ) )
			{
				float dist = Math.Max( req.BlastDistance, 24f );
				float blastOrgan = (rawAmount * 2f) / dist * 0.8f;
				DamageOrganByType( ZOrganType.LungsL, blastOrgan * 0.5f, req );
				DamageOrganByType( ZOrganType.LungsR, blastOrgan * 0.5f, req );
				DamageBone( "chest", blastOrgan * 0.4f, 0.1f, false, req.BreakBoneMul );
				DamageOrganByType( ZOrganType.Brain, blastOrgan / 50f, req );
				ApplyTinnitus( Math.Clamp( 6f * (220f / dist), 1f, 8f ) );
				Disorientation = Math.Min( Disorientation + Math.Clamp( 6f * (200f / dist), 0.5f, 8f ), 10f );
			}
			else if ( isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Crush ) || req.Type.HasFlag( ZDamageType.Fall ) || req.Type.HasFlag( ZDamageType.Generic ) )
			{
				TraceAnatomicalOrgans( req, organDmg, blockedByArmor );
			}
		}

		// Ragdoll/Hitgroup bullet damage multiplier AFTER organ trace, ONLY for Bullet/Sniper (not Buckshot: sv_input.lua:765-767)
		float dmgBefore = rawAmount;
		if ( req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Sniper ) )
			dmgBefore *= ZMath.RagdollDamageBoneMul( req.HitGroup );
		if ( isBallistic )
			req.Force *= ZMath.RagdollForceBoneMul( req.HitGroup );

		if ( Alive )
		{
			if ( req.Type.HasFlag( ZDamageType.NerveGas ) || req.Type.HasFlag( ZDamageType.Poison ) || req.Type.HasFlag( ZDamageType.Acid ) )
			{
				if ( !gasBlocked )
				{
					// Exact sv_input.lua:133-136,1246: d=dmgBefore/12, lungs += (d/10)/4 = dmgBefore/480 (trachea disabled in sv_organs.lua:233)
					float g = dmgBefore / 480f;
					LungLDamage = Math.Min( LungLDamage + g, 1f );
					LungRDamage = Math.Min( LungRDamage + g, 1f );
				}
			}
			if ( req.Type.HasFlag( ZDamageType.Radiation ) )
			{
				// Exact sv_input.lua:140-146,1264: d2 = 2*(dmgBefore/12) -> lungs d2/40 = dmgBefore/240, liver/stomach/intestines d2/20 = dmgBefore/120
				float rLung = dmgBefore / 240f;
				float rOrg = dmgBefore / 120f;
				LungLDamage = Math.Min( LungLDamage + rLung, 1f );
				LungRDamage = Math.Min( LungRDamage + rLung, 1f );
				Liver = Math.Min( Liver + rOrg, 1f );
				Stomach = Math.Min( Stomach + rOrg, 1f );
				Intestines = Math.Min( Intestines + rOrg, 1f );
			}
			if ( req.Type.HasFlag( ZDamageType.Burn ) )
			{
				float lungBurn = Game.Random.Float( 0.0005f, 0.0008f );
				float orgBurn = Game.Random.Float( 0.0001f, 0.0002f );
				LungLDamage = Math.Min( LungLDamage + lungBurn, 1f );
				LungRDamage = Math.Min( LungRDamage + lungBurn, 1f );
				Liver = Math.Min( Liver + orgBurn, 1f );
				Stomach = Math.Min( Stomach + orgBurn, 1f );
				Intestines = Math.Min( Intestines + orgBurn, 1f );
			}

			// 3. Global affliction scaling (exact DamageTypeAffliction: sv_input.lua:563-566, 1178-1269)
			float d = dmgBefore / 12f;
			float dmgBlood = 0f, dmgHurt = 0f, instaPain = 0f, immob = 0f;
			if ( req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Sniper ) ) { dmgBlood = 8f * d; dmgHurt = 5f * d; instaPain = 5f * d; immob = 5f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Buckshot ) ) { dmgBlood = 3f * d; dmgHurt = 5f * d; instaPain = 3f * d; immob = 5f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Slash ) ) { dmgBlood = 12f * d; dmgHurt = 8f * d; instaPain = 9f * d; immob = 6f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Generic ) ) { dmgBlood = Game.Random.Int( 1, 15 ) == 1 ? d * 0.25f : 0f; dmgHurt = 10f * d; instaPain = 6f * d; immob = 5f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Fall ) ) { dmgHurt = 4f * d; instaPain = 3f * d; immob = 3f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Crush ) ) { /* sv_input.lua:1187-1191: 0 affliction */ }
			else if ( req.Type.HasFlag( ZDamageType.Blast ) ) { dmgBlood = 5f * d; dmgHurt = 4f * d; instaPain = 3f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Burn ) ) { dmgHurt = 3f * d; instaPain = 3f * d; req.PainMul = 0.1f; req.ShockMul = 0.1f; }
			else if ( req.Type.HasFlag( ZDamageType.Shock ) || req.Type.HasFlag( ZDamageType.Vehicle ) ) { dmgBlood = Game.Random.Int( 1, 15 ) == 1 ? d * 0.25f : 0f; dmgHurt = 1f * d; instaPain = 1f * d; }
			else if ( req.Type.HasFlag( ZDamageType.NerveGas ) ) { if ( !gasBlocked ) dmgHurt = 5f * d; }
			else if ( req.Type.HasFlag( ZDamageType.Poison ) || req.Type.HasFlag( ZDamageType.Acid ) ) { dmgBlood = 2f * d; dmgHurt = 5f * d; instaPain = 5f * d; immob = 5f * d; }

			if ( req.IsRubber ) dmgBlood = 0f;

			// Exact sv_input.lua:1268 (x2) + 799 (x1.5). Lua bleedMul only feeds attacker harm (L800-802), never wound size.
			dmgBlood *= 2f * 1.5f;
			instaPain /= 20f;

			PainAdd = Math.Min( PainAdd + dmgHurt * req.PainMul * 1.2f, 150f );
			Shock = Math.Min( Shock + instaPain * req.ShockMul * 4.5f * Math.Clamp( req.Penetration / 5f, 1f, 2f ), 70f );
			Immobilization = Math.Min( Immobilization + immob * req.ImmobilizationMul, 30f );
			LastHitTime = Time.Now;
			// Exact sv_input.lua:833-840: +0.3 on bullet/buckshot/slash/burn, plus hurt_add * 0.5 (hurt_add = dmgHurt * 0.5)
			if ( isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Burn ) )
				FearAdd += 0.3f;
			FearAdd = Math.Min( FearAdd + dmgHurt * 0.25f, 3f );

			if ( req.IsTranquilizer )
				Tranquilizer += Math.Max( dmgBefore, 12f );

			if ( req.IsCurarePoisoned && Poison4Start <= 0f )
				Poison4Start = Time.Now;

			// Natural adrenaline spike
			float adrenMul = (req.Type.HasFlag( ZDamageType.Blast ) ? 4f : 1f) * (isBallistic ? 4f : 1f);
			AddNaturalAdrenaline( instaPain * 0.75f * adrenMul );

			// Create bleeding wound (exact sv_input.lua:230-245 full 1.0 * dmgBlood total) + networked blood spray
			bool spawnImpactBlood = false;
			if ( dmgBlood > 0.01f && !blockedByArmor )
			{
				AddWound( dmgBlood, string.IsNullOrEmpty( req.BoneName ) ? "spine_2" : req.BoneName, req.Position, false, null, -req.Direction );
				spawnImpactBlood = true;
			}
			else if ( !blockedByArmor && !req.IsRubber && (isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Blast )
				|| ((req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Generic )) && (rawAmount >= 10f || (req.HitGroup is ZHitGroup.Head or ZHitGroup.Neck && rawAmount >= 2.5f)))) )
			{
				spawnImpactBlood = true;
			}
			if ( spawnImpactBlood )
			{
				float vfxDmg = (req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Generic )) && dmgBlood <= 0.4f
					? MathF.Max( rawAmount * 0.7f, 10f )
					: rawAmount;
				SpawnBloodImpactVfxRpc( req.Position, req.Direction, vfxDmg );
			}

			// Shock knockdown
			float analgMul = Analgesia * 4f + 1f;
			if ( Alive && Shock > ShockTurn * 1.5f * analgMul )
				ply?.Fake?.EnterFake( involuntary: true );

			// Knockback stun window (0.25s)
			if ( Time.Now - _forceAccumTime > 0.25f ) _forceAccum = Vector3.Zero;
			_forceAccumTime = Time.Now;
			_forceAccum += req.Force * 0.5f;
			if ( Alive && _forceAccum.Length > 7000f ) { StunPlayer( 0.5f ); LightStunPlayer( 2f ); }
			else if ( Alive && _forceAccum.Length > 4500f ) LightStunPlayer( 2f );

			// Break Fake ragdoll hand grip on non-crush arm hit (sv_input.lua:1324-1338)
			if ( ply?.Fake?.IsFaked == true && !req.Type.HasFlag( ZDamageType.Crush ) && !blockedByArmor )
			{
				if ( req.HitGroup == ZHitGroup.LeftArm ) ply.Fake.BreakHandGrab( true );
				else if ( req.HitGroup == ZHitGroup.RightArm ) ply.Fake.BreakHandGrab( false );
			}

			// Brain chunks (1/5 chance once per head on ballistic hit, sv_organs.lua:103-106)
			if ( !_spawnedBrainChunks && req.HitGroup == ZHitGroup.Head && !blockedByArmor && BrainNorm > 0.1f && isBallistic && Game.Random.Int( 1, 5 ) == 1 )
			{
				_spawnedBrainChunks = true;
				SpawnGoreVfxRpc( req.Position + req.Direction * 5f, Vector3.Zero, 0f, 3, req.Direction * 1000f, 0.4f );
			}
		}
		else if ( !blockedByArmor && !req.IsRubber && (isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Blast )
			|| ((req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Generic )) && rawAmount >= 10f)) )
		{
			SpawnBloodImpactVfxRpc( req.Position, req.Direction, rawAmount );
		}

		// Dismemberment / Head explosion accumulator (exact hitgroup_max = 100, burst window 0.05*mul, sv_input.lua:926-1010)
		if ( isBallistic || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Blast ) )
		{
			ZHitGroup stackHg = req.HitGroup;
			if ( req.Type.HasFlag( ZDamageType.Blast ) && stackHg is not (ZHitGroup.Head or ZHitGroup.LeftArm or ZHitGroup.RightArm or ZHitGroup.LeftLeg or ZHitGroup.RightLeg) )
			{
				stackHg = Game.Random.FromArray( BlastDismemberGroups );
			}
			float blastMul = req.Type.HasFlag( ZDamageType.Blast ) ? Math.Clamp( 200f / MathF.Max( req.BlastDistance, 15f ), 1f, 6f ) : 1f;
			float hitStack = rawAmount * blastMul;
			_dmgStack.TryGetValue( stackHg, out var st );
			float mul = st.AccumMul + 1f;
			float window = 0.05f * mul;
			float elapsed = Time.Now - st.LastTime;
			float decayed = (st.LastTime > 0f && elapsed < window) ? st.Amount * ((window - elapsed) / window) : 0f;
			float total = decayed + hitStack * mul;
			float nextAccumMul = st.AccumMul + hitStack / 500f;
			_dmgStack[stackHg] = (total, Time.Now, nextAccumMul);

			if ( total > 100f && !blockedByArmor && !req.IsRubber )
			{
				if ( stackHg == ZHitGroup.Head )
				{
					// Exact sv_input.lua:996-1010: only explode head when lethal (Brain >= BrainDeathThreshold, lethal head blast >100, or already dead corpse)
					bool lethalHead = !Alive || Brain >= BrainDeathThreshold || (req.Type.HasFlag( ZDamageType.Blast ) && hitStack > 100f);
					if ( lethalHead )
					{
						_dmgStack[stackHg] = (0f, Time.Now, nextAccumMul);
						// Surface-traced wall behind head + floor beneath victim (never mid-air decal)
						if ( Scene.IsValid() )
						{
							var wallTr = Scene.Trace.Ray( req.Position, req.Position + req.Direction * 120f )
								.WithoutTags( "player", "ragdoll", "weapon", "effect", "trigger", "pickup" ).Run();
							if ( wallTr.Hit ) SpawnDecalVfxRpc( wallTr.HitPosition, wallTr.Normal, 38f );
							var floorTr = Scene.Trace.Ray( req.Position, req.Position + Vector3.Down * 90f )
								.WithoutTags( "player", "ragdoll", "weapon", "effect", "trigger", "pickup" ).Run();
							if ( floorTr.Hit ) SpawnDecalVfxRpc( floorTr.HitPosition, floorTr.Normal, 36f );
						}
						if ( Alive )
						{
							LastDeathCause = "Cranial obliteration";
							KillOrganism( explodeHead: true );
						}
						else if ( !HeadAmputated )
						{
							HeadAmputated = true;
							// Forward same-frame post-kill multi-pellet head explosion to the freshly spawned ZCorpse
							ZCorpse matchedCorpse = null;
							if ( Scene.IsValid() )
							{
								float bestDistSq = 56f * 56f;
								string myName = Player.IsValid() ? Player.RpName : null;
								var corpses = ZCorpse.GetAllInScene( Scene );
								for ( int ci = 0; ci < corpses.Count; ci++ )
								{
									var c = corpses[ci];
									if ( !c.IsValid() || c.HeadExploded || (Time.Now - c.DeathTime) > 2f ) continue;
									float dsq = c.GetCenter().DistanceSquared( req.Position );
									if ( dsq > bestDistSq ) continue;
									if ( !string.IsNullOrEmpty( myName ) && string.Equals( c.RpName, myName, StringComparison.Ordinal ) )
									{
										matchedCorpse = c;
										break;
									}
									bestDistSq = dsq;
									matchedCorpse = c;
								}
							}
							if ( matchedCorpse.IsValid() )
							{
								matchedCorpse.HeadExploded = true;
								matchedCorpse.IdentityHidden = true;
								matchedCorpse.RpName = "Beheaded body";
								matchedCorpse.FountainPulse = MathF.Max( matchedCorpse.FountainPulse, matchedCorpse.Blood > 500f ? 35f : 0f );
								matchedCorpse.TriggerHeadExplosionFx( LastHitForce );
							}
							else
							{
								BroadcastRandomOrgSound( ZGModAssets.HeadExplodes, ZSounds.BoneCrack, req.Position, 0.95f, 0.95f, 1.05f, 2000f );
								SpawnGoreVfxRpc( req.Position, LastHitForce, 0.6f, 5, LastHitForce, 0.9f );
								Player?.ApplyAmputationVisuals();
							}
						}
					}
					else
					{
						_dmgStack[stackHg] = (0f, Time.Now, nextAccumMul);
					}
				}
				else if ( stackHg is ZHitGroup.LeftArm or ZHitGroup.RightArm or ZHitGroup.LeftLeg or ZHitGroup.RightLeg )
				{
					AmputateLimb( stackHg );
					if ( req.Type.HasFlag( ZDamageType.Blast ) )
					{
						float chance = 200f / MathF.Max( req.BlastDistance, 20f );
						foreach ( var limb in LimbHitGroups )
							if ( Game.Random.Float( 0f, 5f ) < chance ) AmputateLimb( limb );
					}
				}
			}
		}

		// Finalize lethal brain trauma after dismemberment check so high-caliber headshots properly trigger explodeHead
		if ( Alive && Brain >= BrainDeathThreshold )
			KillOrganism( explodeHead: false );

		if ( !wasAlive ) return;

		// Sync rough Health shadow for compatibility
		Health = ZMath.Clamp( Health - dmgBefore * 0.25f, 1f, MathF.Max( 1f, MaxHealth ) );

		// Authentic Z-City pain vocalization & 3P hit-flinch on impacts (gunshot, slash, blunt, blast)
		bool isMeleeHit = req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Club );
		if ( Alive && ply is not null && !(ply.Fake?.IsFaked ?? false) && rawAmount >= 2f && (isBallistic || isMeleeHit || req.Type.HasFlag( ZDamageType.Blast )) )
		{
			string flinchZone = req.HitGroup switch
			{
				ZHitGroup.Head or ZHitGroup.Neck => "head",
				ZHitGroup.Stomach or ZHitGroup.Pelvis => "stomach",
				ZHitGroup.LeftArm or ZHitGroup.LeftLeg => "left",
				ZHitGroup.RightArm or ZHitGroup.RightLeg => "right",
				_ => "chest"
			};
			var flatDir = req.Direction.WithZ( 0f );
			var plyRight = ply.SyncedEyeAngles.ToRotation().Right.WithZ( 0f );
			float flinchYaw = (flatDir.LengthSquared > 0.001f && plyRight.LengthSquared > 0.001f)
				? Math.Clamp( Vector3.Dot( flatDir.Normal, plyRight.Normal ), -1f, 1f )
				: 0f;
			float flinchStr = Math.Clamp( (rawAmount / 18f) * (isMeleeHit ? 1.25f : 0.95f) * (req.HitGroup is ZHitGroup.Head or ZHitGroup.Neck ? 1.35f : 1f), 0.55f, 2.2f );
			BroadcastHitFlinchRpc( flinchStr, flinchZone, flinchYaw );
		}
		float vocalThresh = isMeleeHit ? 10f : 18f;
		if ( Alive && !Otrub && !blockedByArmor && dmgBefore >= vocalThresh && Time.Now >= _nextPainVocalTime && ply is not null )
		{
			_nextPainVocalTime = Time.Now + (isMeleeHit ? 1.1f : 2.2f);
			BroadcastPainVocal( ply, ply.GetEyeTransform().Position, isMeleeHit ? 0.90f : 0.82f );
		}

		// Report guilt/harm to game manager & spike dynamic music tension
		if ( dmgBefore > 1f )
			ZGameManager.Current?.NotifyMusicPanic( ply, req.Attacker, dmgBefore );
		if ( Alive && req.Attacker.IsValid() && req.Attacker != GameObject )
		{
			ZGameManager.Current?.OnPlayerHarmed( ply, req.Attacker, Math.Clamp( dmgBefore / 15f, 0.2f, 10f ), req.WeaponId );
		}
	}

	// Exact sv_bone.lua:26-28 + sv_hitboxorgans.lua:112: outer bone absorbs damage & penetration before deeper organs
	private static float ComputeBonePassThrough( float boneVal, float boneDensity, bool isBoneCrush )
	{
		float intact = Math.Clamp( 1f - boneVal, 0f, 1f );
		float absorb = isBoneCrush
			? ZMath.HalfValue2( intact, 1f, 0.5f ) * MathF.Max( MathF.Pow( intact, 0.1f ), 0.5f )
			: intact * boneDensity;
		return Math.Clamp( 1f - absorb, 0.15f, 1f );
	}

	private void TraceAnatomicalOrgans( ZDamageRequest req, float organDmg, bool blockedByArmor )
	{
		LastHitOrgansSummary = "";

		// Exact sv_bone.lua:2-4 vs sv_organs.lua:2-4:
		// DMG_SLASH IS crush for bones (knives/blades do NOT bypass skull/rib/limb bone resistance),
		// while still dealing full piercing organ damage if the blade actually penetrates past bone/muscle.
		bool isBallistic = req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Buckshot ) || req.Type.HasFlag( ZDamageType.Sniper );
		bool isBlast = req.Type.HasFlag( ZDamageType.Blast );
		bool isBoneCrush = !(isBallistic || isBlast) || req.IsRubber || blockedByArmor;
		bool isOrganCrush = isBoneCrush && !(req.Type.HasFlag( ZDamageType.Slash ) && !req.IsRubber && !blockedByArmor);
		bool isSlash = req.Type.HasFlag( ZDamageType.Slash ) && !isOrganCrush;
		bool isBluntHead = !isBallistic && !isSlash && !isBlast;
		// Normalize discrete RNG rolls across MultiDmg divided slash ticks (~5 ticks/swing) so 1 slash never rolls 5x artery/organ RNG
		float slashChanceMul = isSlash ? Math.Clamp( organDmg / 0.5f, 0.22f, 1.0f ) : 1.0f;
		float pen = req.Penetration;

		// 1. Exact 3D anatomical OBB ray trace (1:1 sh_hitboxorgans_manual.lua) for living & faked ValveBiped characters
		var ply = Player.IsValid() ? Player : null;
		bool nonDirectional = req.Type.HasFlag( ZDamageType.Fall ) || req.Type.HasFlag( ZDamageType.Burn ) || req.Type.HasFlag( ZDamageType.Poison ) || req.Type.HasFlag( ZDamageType.Drown );
		if ( ply is not null && !nonDirectional && !isBlast && req.Direction.LengthSquared > 0.0001f )
		{
			float maxDepth = isBallistic
				? Math.Clamp( 14f + pen * 2.4f, 16f, 44f )
				: isSlash
					? Math.Clamp( 10f + pen * 1.5f, 11f, 24f )
					: 14f;
			float boxPad = isSlash ? 0.55f : (isBallistic ? 0.15f : 0.2f);
			int obbCount = ZOrganHitboxes.TraceOrganBoxes( ply, req.Position, req.Direction, maxDepth, _organHitsBuf, boxPad );
			if ( obbCount > 0 )
			{
				_organSeenKeys.Clear();
				_organHitLabels.Clear();
				float remDmg = organDmg;
				float remPen = pen;

				for ( int i = 0; i < obbCount && remDmg > 0.01f; i++ )
				{
					var h = _organHitsBuf[i];
					string key = h.Box.Key;
					if ( !_organSeenKeys.Add( key ) ) continue;

					switch ( key )
					{
						case "skull":
							_organHitLabels.Add( "SKULL" );
							DamageSkull( remDmg, isBoneCrush, req );
							float skullPass = ComputeBonePassThrough( Skull, 0.25f, isBoneCrush );
							remDmg *= skullPass;
							remPen *= skullPass;
							break;

						case "jaw":
							_organHitLabels.Add( "JAW" );
							DamageJaw( remDmg * 0.85f, isBoneCrush, req );
							remDmg *= 0.82f;
							remPen *= 0.85f;
							break;

						case "brain":
							_organHitLabels.Add( "BRAIN" );
							ApplyRealisticBrainHit( req, remDmg, remPen, isBallistic, isSlash, isOrganCrush, isBluntHead );
							break;

						case "spine3":
							_organHitLabels.Add( "NECK SPINE" );
							DamageSpine( "spine3", remDmg * (isSlash ? 0.60f : 0.85f), isBoneCrush, req, canBreakNeck: !isBoneCrush && req.Amount >= 30f );
							remDmg *= ComputeBonePassThrough( Spine3, 0.25f, isBoneCrush );
							break;

						case "arteria":
							if ( !isOrganCrush )
							{
								_organHitLabels.Add( "CAROTID" );
								HitArtery( "arteria", 14f, "neck_0", req );
							}
							break;

						case "spine2":
							_organHitLabels.Add( "SPINE2" );
							DamageSpine( "spine2", remDmg * 0.55f, isBoneCrush, req );
							remDmg *= ComputeBonePassThrough( Spine2, 0.2f, isBoneCrush );
							break;

						case "chest":
							_organHitLabels.Add( "RIBS" );
							int ribsBefore = BrokenRibs;
							DamageBone( "chest", remDmg * 0.25f, 0.1f, isBoneCrush, req.BreakBoneMul );
							PainAdd = Math.Min( PainAdd + remDmg, 150f );
							Shock = Math.Min( Shock + remDmg, 70f );
							if ( BrokenRibs > ribsBefore )
								BroadcastRandomBoneCrack( req.Position, 0.85f );
							float chestPass = ComputeBonePassThrough( Chest, 0.1f, isBoneCrush );
							remDmg *= chestPass;
							remPen *= chestPass;
							break;

						case "heart":
							if ( !isOrganCrush && (!isSlash || remPen >= 2.2f || req.Amount >= 14f) )
							{
								_organHitLabels.Add( "HEART" );
								DamageOrganByType( ZOrganType.Heart, remDmg * (isSlash ? 0.42f : 0.55f), req );
								LastDeathCause = $"Penetrating cardiac trauma ({req.WeaponId})";
							}
							break;

						case "lungsL":
							if ( !isOrganCrush || remDmg >= 0.50f )
							{
								_organHitLabels.Add( "LUNG_L" );
								DamageLung( true, isOrganCrush ? remDmg * 0.35f : remDmg * (isSlash ? 0.80f : 1.0f), req );
							}
							break;

						case "lungsR":
							if ( !isOrganCrush || remDmg >= 0.50f )
							{
								_organHitLabels.Add( "LUNG_R" );
								DamageLung( false, isOrganCrush ? remDmg * 0.35f : remDmg * (isSlash ? 0.80f : 1.0f), req );
							}
							break;

						case "liver":
							if ( !isOrganCrush || remDmg >= 0.65f )
							{
								_organHitLabels.Add( "LIVER" );
								DamageOrganByType( ZOrganType.Liver, isOrganCrush ? remDmg * 0.30f : remDmg * (isSlash ? 0.70f : 0.95f), req );
							}
							break;

						case "stomach":
							if ( !isOrganCrush )
							{
								_organHitLabels.Add( "STOMACH" );
								DamageOrganByType( ZOrganType.Stomach, remDmg * (isSlash ? 0.75f : 1.0f), req );
							}
							break;

						case "pelvis":
							_organHitLabels.Add( "PELVIS" );
							DamageBone( "pelvis", remDmg * 0.5f, 0.2f, isBoneCrush, req.BreakBoneMul );
							PainAdd = Math.Min( PainAdd + remDmg, 150f );
							Shock = Math.Min( Shock + remDmg, 70f );
							float pelvPass = ComputeBonePassThrough( Pelvis, 0.2f, isBoneCrush );
							remDmg *= pelvPass;
							remPen *= pelvPass;
							break;

						case "spine1":
							_organHitLabels.Add( "SPINE1" );
							DamageSpine( "spine1", remDmg * 0.45f, isBoneCrush, req );
							break;

						case "intestines":
							if ( !isOrganCrush )
							{
								_organHitLabels.Add( "INTESTINES" );
								DamageOrganByType( ZOrganType.Intestines, remDmg * (isSlash ? 0.75f : 0.90f), req );
							}
							break;

						case "larmup":
						case "larmdown":
							_organHitLabels.Add( "L_ARM" );
							DamageLimb( "larm", remDmg, isBoneCrush, req, isLeg: false );
							break;

						case "rarmup":
						case "rarmdown":
							_organHitLabels.Add( "R_ARM" );
							DamageLimb( "rarm", remDmg, isBoneCrush, req, isLeg: false );
							break;

						case "llegup":
						case "llegdown":
							_organHitLabels.Add( "L_LEG" );
							DamageLimb( "lleg", remDmg, isBoneCrush, req, isLeg: true );
							break;

						case "rlegup":
						case "rlegdown":
							_organHitLabels.Add( "R_LEG" );
							DamageLimb( "rleg", remDmg, isBoneCrush, req, isLeg: true );
							break;

						case "larmartery":
							if ( !isOrganCrush ) { _organHitLabels.Add( "L_ARM_ART" ); HitArtery( "larmartery", 6f, "arm_upper_L", req ); }
							break;
						case "rarmartery":
							if ( !isOrganCrush ) { _organHitLabels.Add( "R_ARM_ART" ); HitArtery( "rarmartery", 6f, "arm_upper_R", req ); }
							break;
						case "llegartery":
							if ( !isOrganCrush ) { _organHitLabels.Add( "L_LEG_ART" ); HitArtery( "llegartery", 9f, "leg_upper_L", req ); }
							break;
						case "rlegartery":
							if ( !isOrganCrush ) { _organHitLabels.Add( "R_LEG_ART" ); HitArtery( "rlegartery", 9f, "leg_upper_R", req ); }
							break;
					}
				}

				if ( _organHitLabels.Count > 0 )
					LastHitOrgansSummary = string.Join( "+", _organHitLabels );

				// Emit melee hit trace for Host/Admin debug overlay
				if ( !isBallistic && (isSlash || req.Type.HasFlag( ZDamageType.Club )) && Scene.IsValid() )
				{
					var mStart = req.Origin.LengthSquared > 1f ? req.Origin : (req.Position - req.Direction * 18f);
					string mLbl = string.IsNullOrEmpty( LastHitOrgansSummary )
						? $"{req.HitGroup} ({req.Amount:F0})"
						: $"{LastHitOrgansSummary} ({req.Amount:F0})";
					ZHostDebugOverlay.EmitHostBulletTrace( Scene, mStart, req.Position, mStart, ZDebugTraceKind.Melee, mLbl, false );
				}
				return;
			}
		}

		// 2. HitGroup fallback (non-ValveBiped models, blasts, falls, or outer-capsule grazes)
		switch ( req.HitGroup )
		{
			case ZHitGroup.Head:
				DamageSkull( organDmg, isBoneCrush, req );
				float skullPassFb = ComputeBonePassThrough( Skull, 0.25f, isBoneCrush );
				float headOrganDmg = organDmg * skullPassFb;
				float headEffPen = pen * skullPassFb;
				ApplyRealisticBrainHit( req, headOrganDmg, headEffPen, isBallistic, isSlash, isOrganCrush, isBluntHead );
				if ( Game.Random.Float() < (isSlash ? 0.20f * slashChanceMul : 0.30f) )
				{
					DamageJaw( headOrganDmg * 0.8f, isBoneCrush, req );
				}
				break;

			case ZHitGroup.Neck:
				// sh_hitboxorgans_manual.lua:53-79: spine3 is a thin 0.5x0.5u column at back of neck; arteria are 0.25x0.25u tubes
				bool hitNeckSpine = !isSlash
					? (Game.Random.Float() < (pen >= 8f ? 0.75f : 0.55f))
					: (Game.Random.Float() < (req.FromBack || pen >= 8.5f ? 0.65f : 0.25f) * slashChanceMul);
				if ( hitNeckSpine )
					DamageSpine( "spine3", organDmg * (isSlash ? 0.55f : 0.8f), isBoneCrush, req, canBreakNeck: !isBoneCrush && req.Amount >= 30f );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.45f * slashChanceMul : 0.55f) )
					HitArtery( "arteria", 14f, "neck_0", req );
				// Upward gunshot entering through chin/throat penetrates upward into the cranium
				if ( !isOrganCrush && !isSlash && pen >= 2.2f && req.Direction.z > 0.25f )
				{
					LastDeathCause = $"Gunshot wound to the brain ({req.WeaponId})";
					DamageOrganByType( ZOrganType.Brain, MathF.Max( organDmg * 0.9f, 0.28f ), req );
				}
				// Trachea damage intentionally disabled (exact sv_organs.lua:233 `do return 0 end`)
				break;

			case ZHitGroup.Chest:
				bool passedBetweenRibs = !isOrganCrush && Game.Random.Int( 1, 5 ) == 1;
				float chestDmg = organDmg;
				float chestEffPen = pen;
				if ( !passedBetweenRibs )
				{
					int ribsBefore = BrokenRibs;
					DamageBone( "chest", organDmg * 0.25f, 0.1f, isBoneCrush, req.BreakBoneMul );
					PainAdd = Math.Min( PainAdd + organDmg, 150f );
					Shock = Math.Min( Shock + organDmg, 70f );
					if ( BrokenRibs > ribsBefore )
						BroadcastRandomBoneCrack( req.Position, 0.85f );
					float chestPass = ComputeBonePassThrough( Chest, 0.1f, isBoneCrush );
					chestDmg *= chestPass;
					chestEffPen *= chestPass;
				}
				if ( !isOrganCrush )
				{
					float r = Game.Random.Float();
					if ( isSlash )
					{
						// Blades must slip between ribs or have deep penetration to reach heart (1.5x1.5u) or rear spine2 (0.5x0.5u)
						if ( passedBetweenRibs || chestEffPen >= 4.2f )
						{
							if ( r < 0.10f )
							{
								DamageOrganByType( ZOrganType.Heart, chestDmg * 0.30f, req );
								LastDeathCause = $"Penetrating cardiac trauma ({req.WeaponId})";
							}
							else if ( r < 0.65f )
							{
								DamageLung( Game.Random.Int( 0, 1 ) == 0, chestDmg * 0.75f, req );
							}
							else if ( r < 0.80f && (req.FromBack || chestEffPen >= 6.5f) )
							{
								DamageSpine( "spine2", chestDmg * 0.45f, isBoneCrush, req );
							}
						}
						else if ( r < 0.35f )
						{
							DamageLung( Game.Random.Int( 0, 1 ) == 0, chestDmg * 0.45f, req );
						}
					}
					else
					{
						if ( r < 0.18f && chestEffPen >= 3.5f )
						{
							DamageOrganByType( ZOrganType.Heart, chestDmg * 0.35f, req );
							LastDeathCause = $"Penetrating cardiac trauma ({req.WeaponId})";
						}
						else if ( r < 0.76f )
						{
							DamageLung( Game.Random.Int( 0, 1 ) == 0, chestDmg, req );
						}
						else
						{
							DamageSpine( "spine2", chestDmg * 0.45f, isBoneCrush, req );
						}
						// High-penetration rifle rounds pass through lung + spine/heart
						if ( chestEffPen >= 11f && Game.Random.Float() < 0.45f )
							DamageLung( true, chestDmg * 0.6f, req );
					}
				}
				else
				{
					if ( chestDmg >= 0.45f && Game.Random.Int( 1, 4 ) == 1 )
						DamageLung( Game.Random.Int( 0, 1 ) == 0, chestDmg * 0.35f, req );
				}
				break;

			case ZHitGroup.Stomach:
				if ( !isOrganCrush )
				{
					float depthMul = isSlash ? Math.Clamp( pen / 10f, 0.25f, 0.85f ) : 1f;
					float r = Game.Random.Float();
					float liverChance = isSlash ? 0.24f : 0.36f;
					if ( r < liverChance ) DamageOrganByType( ZOrganType.Liver, organDmg * (isSlash ? 0.65f : 0.9f) * depthMul, req );
					else if ( r < liverChance + 0.38f ) DamageOrganByType( ZOrganType.Stomach, organDmg * depthMul, req );
					else DamageOrganByType( ZOrganType.Intestines, organDmg * depthMul, req );
				}
				else
				{
					if ( organDmg >= 0.65f && Game.Random.Float() < 0.20f )
						DamageOrganByType( ZOrganType.Liver, organDmg * 0.30f, req );
				}
				break;

			case ZHitGroup.Pelvis:
				DamageBone( "pelvis", organDmg * 0.5f, 0.2f, isBoneCrush, req.BreakBoneMul );
				PainAdd = Math.Min( PainAdd + organDmg, 150f );
				Shock = Math.Min( Shock + organDmg, 70f );
				float pelvisPass = ComputeBonePassThrough( Pelvis, 0.2f, isBoneCrush );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.35f : 0.55f) )
					DamageOrganByType( ZOrganType.Intestines, organDmg * 0.8f * pelvisPass, req );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.12f : 0.25f) )
					DamageSpine( "spine1", organDmg * 0.4f * pelvisPass, isBoneCrush, req );
				break;

			case ZHitGroup.LeftArm:
				DamageLimb( "larm", organDmg, isBoneCrush, req, isLeg: false );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.20f * slashChanceMul : 0.26f) ) HitArtery( "larmartery", 6f, "arm_upper_L", req );
				break;

			case ZHitGroup.RightArm:
				DamageLimb( "rarm", organDmg, isBoneCrush, req, isLeg: false );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.20f * slashChanceMul : 0.26f) ) HitArtery( "rarmartery", 6f, "arm_upper_R", req );
				break;

			case ZHitGroup.LeftLeg:
				DamageLimb( "lleg", organDmg, isBoneCrush, req, isLeg: true );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.24f * slashChanceMul : 0.30f) ) HitArtery( "llegartery", 9f, "leg_upper_L", req );
				break;

			case ZHitGroup.RightLeg:
				DamageLimb( "rleg", organDmg, isBoneCrush, req, isLeg: true );
				if ( !isOrganCrush && Game.Random.Float() < (isSlash ? 0.24f * slashChanceMul : 0.30f) ) HitArtery( "rlegartery", 9f, "leg_upper_R", req );
				break;
		}
	}

	/// <summary>
	/// Realistic brain trauma model:
	/// - Bumps, fists, rubber, armor-stopped impacts -> non-lethal concussion / disorientation (capped &lt; 0.42 unless extreme crush &gt;= 85 dmg)
	/// - Bullets penetrating skull into brain -> reliably fatal penetrating brain trauma (not 1-dmg snipe on tiny glancing pellets)
	/// - Blades cutting/stabbing into brain -> fatal on genuine penetrating strikes (&gt;= 12 dmg / pen &gt;= 2.5 / fractured skull), non-lethal on tiny scratches
	/// </summary>
	private void ApplyRealisticBrainHit(
		ZDamageRequest req,
		float remDmg,
		float remPen,
		bool isBallistic,
		bool isSlash,
		bool isOrganCrush,
		bool isBluntHead )
	{
		if ( isBallistic && !isOrganCrush )
		{
			bool pierces = remPen >= 1.2f || req.Penetration >= 1.8f || Skull >= 0.45f || req.Amount >= 10f;
			if ( !pierces )
			{
				// Very weak glancing pellet stopped by intact cranium -> concussion only
				Brain = Math.Min( Brain + Math.Clamp( remDmg * 0.35f, 0.02f, 0.22f ), 0.45f );
				Consciousness = ZMath.Approach( Consciousness, 0f, remDmg * 1.4f );
				Disorientation = Math.Min( Disorientation + 2.5f, 10f );
				return;
			}
			LastDeathCause = $"Gunshot wound to the brain ({req.WeaponId})";
			// Any real unblocked live round penetrating into the brain OBB is reliably lethal (Brain >= 0.85)
			float brainInput = MathF.Max( remDmg * 1.25f, req.Amount >= 10f ? 0.30f : remDmg );
			DamageOrganByType( ZOrganType.Brain, brainInput, req );
			return;
		}

		if ( isSlash && !isOrganCrush )
		{
			bool deepBrainCut = req.Amount >= 12f || req.Penetration >= 2.5f || remPen >= 2.0f || Skull >= 0.35f;
			if ( deepBrainCut )
			{
				LastDeathCause = $"Penetrating brain trauma ({req.WeaponId})";
				// Deep blade cut/stab straight into the brain is lethal (DamageOrganByType multiplies by 3 -> >= 0.84)
				float brainInput = MathF.Max( remDmg * 1.15f, 0.28f );
				DamageOrganByType( ZOrganType.Brain, brainInput, req );
			}
			else
			{
				// Shallow scratch on intact skull -> bleed + concussion, not a 1-dmg instant kill
				Brain = Math.Min( Brain + Math.Clamp( remDmg * 0.45f, 0.04f, 0.16f ), 0.45f );
				Consciousness = ZMath.Approach( Consciousness, 0f, remDmg * 1.2f );
				Disorientation = Math.Min( Disorientation + 1.8f, 10f );
			}
			return;
		}

		if ( req.Type.HasFlag( ZDamageType.Blast ) && !isOrganCrush && req.Amount >= 35f )
		{
			LastDeathCause = $"Cranial blast trauma ({req.WeaponId})";
			DamageOrganByType( ZOrganType.Brain, MathF.Max( remDmg * 0.9f, 0.26f ), req );
			return;
		}

		// Blunt bump / fall / fist / club / rubber / armor-stopped: realistic concussion ONLY — never random instant death from a bump or fall!
		if ( isBluntHead || isOrganCrush )
		{
			if ( req.Amount >= 85f && !req.IsRubber && !req.Type.HasFlag( ZDamageType.Fall ) )
			{
				// Extreme crushing head impact (e.g. heavy prop crush; fall fatality is governed strictly by the 3x speed + 10s delayed countdown)
				LastDeathCause = "Severe cranial crush trauma";
				DamageOrganByType( ZOrganType.Brain, MathF.Max( remDmg * 0.85f, 0.72f ), req );
				return;
			}
			if ( req.Amount >= 10f )
			{
				float concAdd = Math.Clamp( remDmg * 0.10f, 0f, 0.14f );
				if ( Brain < 0.40f )
					Brain = Math.Min( Brain + concAdd, 0.40f );
				Disorientation = Math.Min( Disorientation + Math.Clamp( remDmg * 1.8f, 0.5f, 4.5f ), 10f );
				Shock = Math.Min( Shock + Math.Clamp( remDmg * 6f, 0f, 22f ), 70f );
			}
		}
	}

	private float DamageBone( string key, float dmg, float boneDensity, bool isCrush, float breakMul )
	{
		dmg *= breakMul;
		float cur = GetBoneValue( key );
		if ( isCrush )
		{
			float c = ZMath.HalfValue2( 1f - cur, 1f, 0.5f );
			dmg /= Math.Max( 10f * c * boneDensity, 1f );
		}
		float next = Math.Min( cur + dmg, 1f );
		SetBoneValue( key, next );
		return next - cur;
	}

	private void DamageLimb( string key, float dmg, bool isCrush, ZDamageRequest req, bool isLeg )
	{
		float d = dmg * 4f * (isLeg ? 1.15f : 1.0f);
		if ( req.Type.HasFlag( ZDamageType.Crush ) && d > 4f && !IsLimbAmputated( key ) )
		{
			var hg = key switch
			{
				"lleg" => ZHitGroup.LeftLeg,
				"rleg" => ZHitGroup.RightLeg,
				"larm" => ZHitGroup.LeftArm,
				_ => ZHitGroup.RightArm
			};
			AmputateLimb( hg );
			return;
		}
		if ( GetBoneValue( key ) >= 1f || IsLimbAmputated( key ) ) return;

		DamageBone( key, d, 0.3f, isCrush, req.BreakBoneMul );
		float newVal = GetBoneValue( key );
		SetBoneValue( key, newVal * 0.5f );

		float thresh = isLeg ? 0.7f : 0.6f;
		bool blunt = req.Type.HasFlag( ZDamageType.Club ) || req.Type.HasFlag( ZDamageType.Crush ) || req.Type.HasFlag( ZDamageType.Fall );
		if ( newVal < thresh || (newVal < 1f && !blunt) ) return;

		if ( newVal >= 1f && (!blunt || Game.Random.Int( 1, 3 ) != 1) )
		{
			SetBoneValue( key, 1f );
			PainAdd = Math.Min( PainAdd + 55f, 150f );
			AddNaturalAdrenaline( 1f );
			FearAdd = Math.Min( FearAdd + 0.5f, 3f );
			BroadcastRandomBoneCrack( req.Position, 0.9f );
			if ( isLeg ) { Immobilization = Math.Min( Immobilization + newVal * 25f, 30f ); LightStunPlayer( 2f ); }
			Player?.Notify( isLeg ? "AGH! My leg just snapped!" : "My arm is broken!", ZNotifyTone.Danger, 5f );
		}
		else
		{
			SetDislocation( key, true );
			PainAdd = Math.Min( PainAdd + 35f, 150f );
			AddNaturalAdrenaline( 0.5f );
			FearAdd = Math.Min( FearAdd + 0.5f, 3f );
			BroadcastRandomBoneCrack( req.Position, 0.8f );
			if ( isLeg ) { Immobilization = Math.Min( Immobilization + newVal * 10f, 30f ); LightStunPlayer( 2f ); }
			Player?.Notify( isLeg ? "I dislocated my leg!" : "I dislocated my arm!", ZNotifyTone.Warn, 4f );
		}
	}

	private void DamageSpine( string key, float dmg, bool isCrush, ZDamageRequest req, bool canBreakNeck = false )
	{
		if ( req.Type.HasFlag( ZDamageType.Blast ) ) dmg /= 3f;
		float limit = key switch { "spine1" => FakeSpine1, "spine2" => FakeSpine2, "spine3" => FakeSpine3, _ => 1f };
		float before = GetBoneValue( key );
		// Exact sv_bone.lua:202: spine() returns immediately once org[spineN] >= fake_spineN (applies to blunt impacts too)
		if ( before >= limit ) return;

		DamageBone( key, dmg * 2f, 0.1f, isCrush, req.BreakBoneMul );
		float after = GetBoneValue( key );
		if ( before < limit && after >= limit )
		{
			BroadcastRandomBoneCrack( req.Position, 1f );
			PainAdd = Math.Min( PainAdd + 25f, 150f );
			Player?.Notify( "I can't feel my body... my spine...", ZNotifyTone.Danger, 6f );
		}
		if ( key == "spine3" && canBreakNeck && after >= 0.8f )
		{
			LastDeathCause = "Cervical spine fracture (broken neck)";
			NeckBroken = true;
			Spine3 = 1f;
			BroadcastOrgSound( ZGModAssets.SndNeckSnap, ZSounds.BoneCrack, req.Position, 1f, Game.Random.Float( 0.95f, 1.05f ), 1500f );
			KillOrganism();
			return;
		}
		PainAdd = Math.Min( PainAdd + dmg * 2f, 150f );
		Shock = Math.Min( Shock + dmg * 5f, 70f );
		LightStunPlayer( 1.2f );
	}

	private void DamageJaw( float dmg, bool isCrush, ZDamageRequest req )
	{
		float oldDmg = Jaw;
		float delta = DamageBone( "jaw", dmg, 0.25f, isCrush, req.BreakBoneMul );
		Shock = Math.Min( Shock + dmg * 3f, 70f );
		if ( Jaw >= 1f )
		{
			Shock = Math.Min( Shock + dmg * 40f, 70f );
			AvgPain = Math.Min( AvgPain + dmg * 30f, 150f );
			if ( oldDmg < 1f ) BroadcastRandomBoneCrack( req.Position, 0.85f );
		}
		if ( delta > Game.Random.Float( 0.1f, 0.3f ) )
		{
			if ( !JawDislocation ) BroadcastRandomBoneCrack( req.Position, 0.8f );
			JawDislocation = true;
			Shock = Math.Min( Shock + dmg * 20f, 70f );
			AvgPain = Math.Min( AvgPain + dmg * 20f, 150f );
		}
		if ( dmg > 0.2f ) LightStunPlayer( 1f + dmg );
	}

	private void DamageSkull( float dmg, bool isCrush, ZDamageRequest req )
	{
		float oldDmg = Skull;
		float delta = DamageBone( "skull", dmg, 0.25f, isCrush, req.BreakBoneMul );
		Shock = Math.Min( Shock + dmg * 3f + (dmg > 1f ? 50f : dmg * 10f), 70f );
		Disorientation = Math.Min( Disorientation + dmg, 10f );
		if ( Skull >= 1f )
		{
			Shock = Math.Min( Shock + dmg * 40f, 70f );
			AvgPain = Math.Min( AvgPain + dmg * 30f, 150f );
			if ( oldDmg < 1f ) BroadcastRandomBoneCrack( req.Position, 0.9f );
		}
		// Gate concussion/brain-shock roll on meaningful head impact (dmg >= 0.35f) and cap blunt/fall bump concussion below lethal (< 0.40f)
		bool isBluntImpact = (isCrush && !req.Type.HasFlag( ZDamageType.Slash ) && req.Amount < 85f) || req.Type.HasFlag( ZDamageType.Fall );
		float skullBrainCap = isBluntImpact ? 0.40f : BrainMax;
		bool rnd = dmg >= 0.35f && (Game.Random.Int( 1, 10 ) == 1 || req.Type.HasFlag( ZDamageType.Crush ));
		if ( rnd )
		{
			Consciousness = ZMath.Approach( Consciousness, 0f, dmg * 2f );
			if ( Brain < skullBrainCap )
				Brain = Math.Min( Brain + dmg * 0.05f, skullBrainCap );
		}
		if ( delta > 0.6f && Brain < skullBrainCap ) Brain = Math.Min( Brain + 0.1f, skullBrainCap );
		if ( dmg >= 0.35f && Brain >= 0.01f && Game.Random.Int( 1, 3 ) == 1 && (rnd || delta > 0.6f) )
		{
			Shock = 70f;
			FencingUntil = Math.Max( FencingUntil, Time.Now + Game.Random.Float( 3f, 8f ) );
			if ( BrainNorm >= 0.25f ) Posturing = true;
		}
		if ( dmg > 0.4f ) LightStunPlayer( 1f + dmg );
	}

	private void DamageLung( bool left, float dmg, ZDamageRequest req )
	{
		bool puncture = req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Sniper ) || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Buckshot ) || Game.Random.Int( 1, 3 ) == 1;
		if ( left )
		{
			float before = LungLDamage;
			LungLDamage = Math.Min( LungLDamage + dmg * 0.25f, 1f );
			if ( puncture ) LungLPuncture = Math.Min( LungLPuncture + dmg, 1f );
			InternalBleed += (LungLDamage - before) * 2f;
		}
		else
		{
			float before = LungRDamage;
			LungRDamage = Math.Min( LungRDamage + dmg * 0.25f, 1f );
			if ( puncture ) LungRPuncture = Math.Min( LungRPuncture + dmg, 1f );
			InternalBleed += (LungRDamage - before) * 2f;
		}
	}

	private void DamageOrganByType( ZOrganType organ, float dmg, ZDamageRequest req )
	{
		bool isCrush = !(req.Type.HasFlag( ZDamageType.Bullet ) || req.Type.HasFlag( ZDamageType.Sniper ) || req.Type.HasFlag( ZDamageType.Buckshot ) || req.Type.HasFlag( ZDamageType.Slash ) || req.Type.HasFlag( ZDamageType.Blast ));
		float mul = isCrush ? 1f : 3f;
		switch ( organ )
		{
			case ZOrganType.Heart:
				float hb = Heart;
				Heart = Math.Min( Heart + dmg * 0.3f * mul, 1f );
				Shock = Math.Min( Shock + dmg * 20f, 70f );
				InternalBleed += (Heart - hb) * 10f;
				break;
			case ZOrganType.Liver:
				float lb = Liver;
				Liver = Math.Min( Liver + dmg, 1f );
				float ld = Liver - lb;
				Shock = Math.Min( Shock + dmg * 20f, 70f );
				PainAdd = Math.Min( PainAdd + dmg * 35f, 150f );
				InternalBleed += ld * 4f;
				if ( Analgesia < 0.4f && ld >= 0.2f ) StunPlayer( 2f );
				break;
			case ZOrganType.Stomach:
				float sb = Stomach;
				Stomach = Math.Min( Stomach + dmg * mul, 1f );
				InternalBleed += (Stomach - sb) * 2f;
				break;
			case ZOrganType.Intestines:
				float ib = Intestines;
				Intestines = Math.Min( Intestines + dmg * mul, 1f );
				InternalBleed += (Intestines - ib) * 2f;
				break;
			case ZOrganType.Brain:
				float bb = Brain;
				Brain = Math.Min( Brain + dmg * mul, BrainMax );
				if ( Brain - bb > 0.01f && Game.Random.Int( 1, 3 ) == 1 )
				{
					Shock = 70f;
					FencingUntil = Math.Max( FencingUntil, Time.Now + Game.Random.Float( 3f, 8f ) );
					if ( BrainNorm >= 0.25f ) Posturing = true;
				}
				Consciousness = ZMath.Approach( Consciousness, 0f, dmg * 3f );
				Disorientation = Math.Min( Disorientation + dmg, 10f );
				Shock = Math.Min( Shock + dmg * 3f, 70f );
				PainAdd = Math.Min( PainAdd + dmg * 10f, 150f );
				// Lethal Brain >= BrainDeathThreshold kill is finalized in ApplyDamage after _dmgStack so head explosions trigger cleanly.
				break;
		}
	}

	private void HitArtery( string arteryKey, float size, string bone, ZDamageRequest req, bool fromAmputation = false )
	{
		if ( !fromAmputation && (req.Type.HasFlag( ZDamageType.Blast ) || req.IsRubber) ) return;
		if ( !fromAmputation && req.Type.HasFlag( ZDamageType.Slash ) && req.Amount < 14f && Game.Random.Int( 1, 5 ) != 1 ) return;
		string limbKey = arteryKey?.Replace( "artery", "" ) ?? "";
		if ( !fromAmputation && IsLimbAmputated( limbKey ) ) return;

		PainAdd = Math.Min( PainAdd + req.Amount * 0.25f, 150f );
		if ( fromAmputation )
		{
			ArterialWounds.RemoveAll( w => w.ArteryKey == arteryKey );
		}
		else
		{
			switch ( arteryKey )
			{
				case "arteria": if ( ArteriaNeck ) return; break;
				case "rarmartery": if ( RArmArtery ) return; break;
				case "larmartery": if ( LArmArtery ) return; break;
				case "rlegartery": if ( RLegArtery ) return; break;
				case "llegartery": if ( LLegArtery ) return; break;
			}
		}
		switch ( arteryKey )
		{
			case "arteria": ArteriaNeck = true; break;
			case "rarmartery": RArmArtery = true; break;
			case "larmartery": LArmArtery = true; break;
			case "rlegartery": RLegArtery = true; break;
			case "llegartery": LLegArtery = true; break;
		}
		AddWound( size, bone, req.Position, true, arteryKey, -req.Direction );
		Player?.Notify( arteryKey == "arteria" ? "MY NECK! ARTERIAL BLEEDING!" : "Blood is spraying! I hit an artery!", ZNotifyTone.Danger, 6f );
	}

	public void AddWound( float size, string bone, Vector3 worldPos, bool arterial, string arteryKey, Vector3 spurtDir, Vector3? explicitLocalOffset = null, Vector3? explicitLocalDir = null )
	{
		if ( !float.IsFinite( size ) || size <= 0f ) return;
		var safeSpurt = (IsFinite( spurtDir ) && spurtDir.LengthSquared > 0.0001f) ? spurtDir.Normal : Vector3.Up;
		Vector3 localOff = Vector3.Zero;
		Vector3 localDir = Vector3.Zero;
		if ( explicitLocalOffset.HasValue && IsFinite( explicitLocalOffset.Value ) )
		{
			localOff = explicitLocalOffset.Value;
		}
		else if ( IsFinite( worldPos ) && Player.IsValid() && Player.TryGetBoneWorld( bone ?? "spine_2", out var bt, out _ ) && IsFinite( bt.Position ) )
		{
			localOff = bt.PointToLocal( worldPos );
			if ( localOff.Length > 18f ) localOff = localOff.Normal * 18f;
			localDir = (bt.Rotation.Inverse * safeSpurt).Normal;
		}
		if ( explicitLocalDir.HasValue && IsFinite( explicitLocalDir.Value ) && explicitLocalDir.Value.LengthSquared > 0.0001f )
		{
			localDir = explicitLocalDir.Value.Normal;
		}

		if ( arterial )
		{
			ArterialWounds.Add( new ZWound
			{
				Size = size,
				BoneName = bone,
				LocalOffset = localOff,
				LocalDir = localDir,
				IsArterial = true,
				ArteryKey = arteryKey,
				SpurtDir = safeSpurt,
				LastBleed = Time.Now
			} );
			ArterialCount = ArterialWounds.Count;
			return;
		}
		if ( Wounds.Count >= 30 )
		{
			Wounds[^1].Size += size;
			return;
		}
		Wounds.Add( new ZWound { Size = size, BoneName = bone, LocalOffset = localOff, LocalDir = localDir, LastBleed = Time.Now } );
		// Keep ascending so Wounds[^1] is the largest/worst wound for ZFakeRagdoll wound-clutching (sv_control.lua:333)
		Wounds.Sort( ( a, b ) => a.Size.CompareTo( b.Size ) );
		WoundCount = Wounds.Count;
	}

	public void AmputateLimb( ZHitGroup hg )
	{
		string artery = null, stumpBone = null, severedBone = null;
		bool wasHandcuffed = Handcuffed;
		bool isArm = false;
		switch ( hg )
		{
			case ZHitGroup.LeftArm: if ( LArmAmputated ) return; LArmAmputated = true; LArm = 1f; Handcuffed = false; isArm = true; artery = "larmartery"; stumpBone = "arm_upper_L"; severedBone = "arm_lower_L"; break;
			case ZHitGroup.RightArm: if ( RArmAmputated ) return; RArmAmputated = true; RArm = 1f; Handcuffed = false; isArm = true; artery = "rarmartery"; stumpBone = "arm_upper_R"; severedBone = "arm_lower_R"; break;
			case ZHitGroup.LeftLeg: if ( LLegAmputated ) return; LLegAmputated = true; LLeg = 1f; artery = "llegartery"; stumpBone = "leg_upper_L"; severedBone = "leg_lower_L"; break;
			case ZHitGroup.RightLeg: if ( RLegAmputated ) return; RLegAmputated = true; RLeg = 1f; artery = "rlegartery"; stumpBone = "leg_upper_R"; severedBone = "leg_lower_R"; break;
			default: return;
		}
		var pos = GetVisualCenter();
		Vector3 outwardWorldDir = Vector3.Up;
		float stumpLen = isArm ? 11f : 15f;
		if ( Player.IsValid() && Player.TryGetBoneWorld( stumpBone, out var stumpTx, out _ ) && IsFinite( stumpTx.Position ) )
		{
			if ( Player.TryGetBoneWorld( severedBone, out var sevTx, out _ ) && IsFinite( sevTx.Position ) )
			{
				pos = sevTx.Position;
				var delta = sevTx.Position - stumpTx.Position;
				if ( delta.Length > 1f ) { stumpLen = Math.Clamp( delta.Length, 4f, 22f ); outwardWorldDir = delta.Normal; }
			}
			else
			{
				outwardWorldDir = stumpTx.Rotation.Forward;
				pos = stumpTx.PointToWorld( new Vector3( stumpLen, 0f, 0f ) );
			}
		}
		// Exact sv_input.lua:170-185: attach amputation artery to parent stump bone shooting outward along stump
		ArterialWounds.RemoveAll( w => w.ArteryKey == artery );
		switch ( artery )
		{
			case "rarmartery": RArmArtery = true; break;
			case "larmartery": LArmArtery = true; break;
			case "rlegartery": RLegArtery = true; break;
			case "llegartery": LLegArtery = true; break;
		}
		AddWound( 10f, stumpBone, pos, true, artery, outwardWorldDir, explicitLocalOffset: new Vector3( stumpLen, 0f, 0f ), explicitLocalDir: Vector3.Forward );
		// Exact sv_input.lua:189-191: 5 x AddWoundManual(50) -> 5 x 25 = 125 total wound size on stump
		for ( int i = 0; i < 5; i++ ) AddWound( 25f, stumpBone, pos, false, null, outwardWorldDir, explicitLocalOffset: new Vector3( stumpLen, 0f, 0f ) );
		PainAdd = Math.Min( PainAdd + 55f, 150f );
		AddNaturalAdrenaline( 1f );
		FearAdd = Math.Min( FearAdd + 0.5f, 3f );
		if ( !isArm )
		{
			Immobilization = Math.Min( Immobilization + 25f, 30f );
			LightStunPlayer( 2f );
		}
		// Exact sv_input.lua:1574-1593: drop physical weapon_handcuffs when amputating a cuffed arm
		if ( isArm && wasHandcuffed && Scene.IsValid() )
		{
			var cuffs = ZWeaponItem.Create( "weapon_handcuffs" );
			if ( cuffs is not null )
				ZWorldPickup.SpawnWeapon( Scene, cuffs, pos + Vector3.Up * 6f, Vector3.Up * 45f + Vector3.Random * 35f );
		}
		BroadcastRandomOrgSound( ZGModAssets.HeadExplodes, ZSounds.BoneCrack, pos, 0.95f, 0.95f, 1.05f, 2000f );
		SpawnGoreVfxRpc( pos, outwardWorldDir * 350f + Vector3.Up * 120f, 0.5f, 4, outwardWorldDir * 400f + Vector3.Up * 150f, 0.9f );
		BroadcastRandomBoneCrack( pos, 1f );
		if ( hg == ZHitGroup.LeftArm && Player?.Inventory.IsValid() == true ) Player.Inventory.HasFlashlight = false;
		Player?.ApplyAmputationVisuals();
		Player?.Notify( "MY LIMB IS GONE!", ZNotifyTone.Danger, 7f );
		if ( LArmAmputated && RArmAmputated ) Player?.Inventory?.SelectHands();
	}

	public void ApplyRagdollImpact( ZHitGroup hg, float speed, float dotNormal, bool nonWorld, float theirMass, Vector3 hitPos, bool roughSurface, float deltaTime = 0.35f, float spineForwardDot = -1f )
	{
		if ( !Networking.IsHost || GodMode || !Alive ) return;
		if ( !float.IsFinite( speed ) || !float.IsFinite( dotNormal ) || !float.IsFinite( theirMass ) || speed < 350f ) return;
		if ( !IsFinite( hitPos ) ) hitPos = GetVisualCenter();

		float fallMul = Math.Clamp( ZConVars.FallDamageMul, 0f, 5f );
		float ragSafe = Math.Clamp( ZConVars.FallSafeSpeed, 200f, 1200f ) + 20f;
		ZPlayerClassId? plyClass = Player.IsValid() ? Player.PlayerClass : null;

		if ( !nonWorld )
		{
			if ( BerserkActive || fallMul <= 0.001f ) return;
			if ( plyClass == ZPlayerClassId.Slugcat )
			{
				if ( speed > 1000f ) LightStunPlayer( 2f );
				return;
			}
			bool isSuperMario = ZGameManager.Current?.ModeId == ZGameModeId.Homicide
				&& ZGameManager.Current.HomicideSubMode == ZHomicideSubMode.SuperMario;
			if ( isSuperMario ) ragSafe += 120f;
			if ( plyClass == ZPlayerClassId.Gordon )
			{
				ragSafe += 100f;
				fallMul *= 0.5f;
			}
			// Ignore gentle sub-threshold ragdoll world bumps (below ~450 HU/s at default safeSpeed 500)
			if ( speed < ragSafe - 70f ) return;
		}

		// Clamp static-world deltaTime tightly so idle time before a small drop never inflates low-speed bump damage
		float maxDt = nonWorld ? 2.0f : 0.35f;
		float safeDt = float.IsFinite( deltaTime ) ? Math.Clamp( deltaTime, 0.05f, maxDt ) : 0.25f;

		// Exact sv_input.lua:1385 base collision trauma, plus smooth world fallFloor synchronized with standing fall curve
		float absDot = MathF.Abs( dotNormal );
		float dmg = speed / 5350f * safeDt * (nonWorld ? Math.Clamp( theirMass / 20f, 0f, 1f ) : 1f) * absDot;
		if ( !nonWorld )
		{
			if ( speed >= ragSafe )
			{
				float fallFloor = ZMath.Remap( speed, ragSafe, ragSafe + 460f, 0.12f, 3.2f ) * absDot;
				dmg = MathF.Max( dmg, fallFloor );
			}
			dmg *= fallMul;
		}
		if ( dmg * 20f < 0.1f ) return;
		dmg = Math.Min( dmg * 1.5f, 5f );

		if ( Superfighter )
		{
			Health -= dmg;
			if ( Health <= 0f )
			{
				LastDeathCause = "Overwhelming impact";
				KillOrganism();
			}
			return;
		}

		// Use ZDamageType.Fall for static world impacts so falling in ragdoll never triggers Crush limb amputation;
		// preserve ZDamageType.Crush for high-energy moving prop impacts (nonWorld == true).
		var req = new ZDamageRequest
		{
			Amount = dmg * 20f,
			Type = nonWorld ? ZDamageType.Crush : ZDamageType.Fall,
			Position = hitPos,
			HitGroup = hg,
			BreakBoneMul = 1f,
			Direction = Vector3.Down
		};
		float axialDot = (float.IsFinite( spineForwardDot ) && spineForwardDot >= 0f) ? spineForwardDot : MathF.Abs( dotNormal );

		switch ( hg )
		{
			case ZHitGroup.LeftLeg: if ( dmg * 3f > 0.25f ) DamageLimb( "lleg", dmg * Game.Random.Float( 1f, 2f ), true, req, true ); break;
			case ZHitGroup.RightLeg: if ( dmg * 3f > 0.25f ) DamageLimb( "rleg", dmg * Game.Random.Float( 1f, 2f ), true, req, true ); break;
			case ZHitGroup.LeftArm: if ( dmg * 2f > 0.2f ) DamageLimb( "larm", dmg * Game.Random.Float( 1f, 2f ), true, req, false ); break;
			case ZHitGroup.RightArm: if ( dmg * 2f > 0.2f ) DamageLimb( "rarm", dmg * Game.Random.Float( 1f, 2f ), true, req, false ); break;
			case ZHitGroup.Chest:
				if ( dmg * 3f > 0.25f )
				{
					int ribsBefore = BrokenRibs;
					DamageBone( "chest", dmg * 3f * 0.25f, 0.1f, true, 1f ); // sv_bone.lua:376 dmg/4
					if ( BrokenRibs > ribsBefore ) BroadcastRandomBoneCrack( hitPos, 0.85f );
				}
				if ( axialDot > 0.6f && Game.Random.Int( 1, 3 ) > 1 ) DamageSpine( "spine2", dmg * 3f, true, req );
				break;
			case ZHitGroup.Stomach:
			case ZHitGroup.Pelvis:
				if ( dmg * 3f > 0.25f ) DamageBone( "pelvis", dmg * 3f * 0.5f, 0.2f, true, 1f ); // sv_bone.lua:403 dmg*0.5
				if ( axialDot > 0.6f && Game.Random.Int( 1, 3 ) > 1 ) DamageSpine( "spine1", dmg * 3f, true, req );
				break;
			case ZHitGroup.Head:
				bool helmet = Player?.Armor?.HasHelmet ?? false;
				DamageSkull( dmg * 6f * (helmet ? 0.2f : 1f), true, req );
				float headConsMul = nonWorld ? 20f : 2.5f;
				Consciousness = ZMath.Approach( Consciousness, 0f, dmg * headConsMul * (helmet ? 0.2f : 1f) );
				if ( (nonWorld || dmg >= 0.35f) && Game.Random.Int( 1, 4 ) == 1 )
					DamageSpine( "spine3", dmg * 3f * (helmet ? 0.5f : 1f), true, req, canBreakNeck: nonWorld );
				float koThresh = nonWorld ? 0.05f : 0.35f;
				if ( dmg > koThresh && !helmet )
				{
					Consciousness = Math.Min( Consciousness, 0.05f );
					Otrub = true;
					Shock = Math.Min( Shock + 10f, 70f );
				}
				break;
		}
		if ( roughSurface && dmg * 3f > 0.17f && Game.Random.Int( 0, 1 ) == 1 )
			AddWound( dmg * 2.5f, "spine_2", hitPos, false, null, Vector3.Up ); // sv_input.lua:1459 AddWoundManual(dmg*5)/2
		if ( dmg > 0.2f ) InternalBleed += dmg * 2.5f;
		AddNaturalAdrenaline( Math.Min( dmg * 0.5f, 4f ) );
		PainAdd = Math.Min( PainAdd + dmg * 20f, 150f );
		Shock = Math.Min( Shock + dmg * 20f, 70f );
		FearAdd = Math.Min( FearAdd + dmg * 0.5f, 3f );
		LastHitTime = Time.Now;

		// 3x fatal fall speed threshold (default 520 + 2420 = 2940 HU/s) with 10s delayed agonal death
		float ragFatalSpeed = ragSafe + 2420f / Math.Clamp( MathF.Sqrt( fallMul ), 0.5f, 1.5f );
		if ( !nonWorld && speed >= ragFatalSpeed && absDot >= 0.45f && Alive && !BerserkActive )
		{
			ScheduleFatalFallDeath( 10f );
		}
		// Impact foley audio is handled by ZFakeRagdoll.TickImpactDamageAndFoley (avoid double impact sound per #190).
	}

	private bool IsLimbAmputated( string key ) => key switch
	{
		"lleg" => LLegAmputated,
		"rleg" => RLegAmputated,
		"larm" => LArmAmputated,
		"rarm" => RArmAmputated,
		_ => false
	};

	private float GetBoneValue( string key ) => key switch
	{
		"lleg" => LLeg, "rleg" => RLeg, "larm" => LArm, "rarm" => RArm,
		"spine1" => Spine1, "spine2" => Spine2, "spine3" => Spine3,
		"skull" => Skull, "jaw" => Jaw, "chest" => Chest, "pelvis" => Pelvis,
		_ => 0f
	};

	private void SetBoneValue( string key, float v )
	{
		switch ( key )
		{
			case "lleg": LLeg = v; break;
			case "rleg": RLeg = v; break;
			case "larm": LArm = v; break;
			case "rarm": RArm = v; break;
			case "spine1": Spine1 = v; break;
			case "spine2": Spine2 = v; break;
			case "spine3": Spine3 = v; break;
			case "skull": Skull = v; break;
			case "jaw": Jaw = v; break;
			case "chest": Chest = v; break;
			case "pelvis": Pelvis = v; break;
		}
	}

	private void SetDislocation( string key, bool v )
	{
		switch ( key )
		{
			case "lleg": LLegDislocation = v; break;
			case "rleg": RLegDislocation = v; break;
			case "larm": LArmDislocation = v; break;
			case "rarm": RArmDislocation = v; break;
			case "jaw": JawDislocation = v; break;
		}
	}
}

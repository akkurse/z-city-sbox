namespace ZCity;

public sealed partial class ZOrganism
{
	public bool ApplyBandage( ref float pool, bool isDoctor, out string message )
	{
		bool did = false;
		message = "No wounds or fractures need bandaging.";
		if ( !float.IsFinite( pool ) || pool <= 0f ) return false;

		Wounds.Sort( ( a, b ) => b.Size.CompareTo( a.Size ) );
		int bMaskAdd = 0;
		for ( int i = 0; i < Wounds.Count && pool > 0f; i++ )
		{
			if ( !float.IsFinite( Wounds[i].Size ) || Wounds[i].Size <= 0f ) continue;
			float take = Math.Min( pool, Wounds[i].Size );
			Wounds[i].Size -= take;
			pool -= take;
			if ( Wounds[i].Size <= 0.1f ) Wounds[i].Size = 0f;
			if ( pool <= 0.1f ) pool = 0f;
			bMaskAdd |= BoneToBandageBit( Wounds[i].BoneName );
			did = true;
		}
		Wounds.RemoveAll( w => !float.IsFinite( w.Size ) || w.Size <= 0f );
		Wounds.Sort( ( a, b ) => a.Size.CompareTo( b.Size ) ); // keep Wounds[^1] as worst remaining wound for ragdoll clutching
		WoundCount = Wounds.Count;
		if ( WoundCount == 0 && ArterialCount == 0 ) BleedRate = 0f;

		float splintCost = isDoctor ? 5f : 25f;
		// Exact weapon_bandage_sh.lua:558: allow re-bandaging a re-fractured skull >= 0.6f
		if ( pool >= splintCost && Skull >= 0.6f ) { Skull = 0.59f; BandagedSkull = true; pool -= splintCost; AvgPain = Math.Max( 0f, AvgPain - 7f ); did = true; }
		if ( pool >= splintCost && Chest >= 1f ) { Chest = 0.95f; pool -= splintCost; AvgPain = Math.Max( 0f, AvgPain - 7f ); bMaskAdd |= 1 << 0; did = true; }
		if ( pool >= splintCost && LLeg >= 1f && !LLegAmputated ) { LLeg = 0.95f; pool -= splintCost; AvgPain = Math.Max( 0f, AvgPain - 7f ); bMaskAdd |= 1 << 10; did = true; }
		if ( pool >= splintCost && RLeg >= 1f && !RLegAmputated ) { RLeg = 0.95f; pool -= splintCost; AvgPain = Math.Max( 0f, AvgPain - 7f ); bMaskAdd |= 1 << 12; did = true; }
		if ( pool >= splintCost && LArm >= 1f && !LArmAmputated ) { LArm = 0.95f; pool -= splintCost; AvgPain = Math.Max( 0f, AvgPain - 7f ); bMaskAdd |= 1 << 4; did = true; }
		if ( pool >= splintCost && RArm >= 1f && !RArmAmputated ) { RArm = 0.95f; pool -= splintCost; AvgPain = Math.Max( 0f, AvgPain - 7f ); bMaskAdd |= 1 << 7; did = true; }
		if ( pool <= 0.1f ) pool = 0f;

		if ( did )
		{
			if ( Player.IsValid() && bMaskAdd != 0 ) Player.BandagedMask |= bMaskAdd;
			BroadcastOrgSound( "", ZSounds.Bandage, GetVisualCenter(), 0.85f, Game.Random.Float( 0.95f, 1.05f ), 1200f );
			message = WoundCount == 0 ? "Bandaged and stabilized external wounds." : $"Applied bandage ({WoundCount} wounds left).";
		}
		return did;
	}

	private static int BoneToBandageBit( string bone )
	{
		if ( string.IsNullOrEmpty( bone ) ) return 1 << 0;
		string b = bone.ToLowerInvariant();
		if ( b.Contains( "pelvis" ) || b.Contains( "spine_0" ) || b.Contains( "spine0" ) ) return 1 << 1;
		if ( b.Contains( "spine_1" ) || b.Contains( "spine1" ) ) return 1 << 1;
		if ( b.Contains( "spine" ) ) return 1 << 0;
		bool left = b.EndsWith( "_l" ) || b.Contains( "_l_" ) || b.Contains( "left" );
		if ( b.Contains( "upperarm" ) || b.Contains( "arm_upper" ) ) return 1 << (left ? 3 : 6);
		if ( b.Contains( "forearm" ) || b.Contains( "arm_lower" ) ) return 1 << (left ? 4 : 7);
		if ( b.Contains( "hand" ) ) return 1 << (left ? 5 : 8);
		if ( b.Contains( "thigh" ) || b.Contains( "leg_upper" ) ) return 1 << (left ? 9 : 11);
		if ( b.Contains( "calf" ) || b.Contains( "leg_lower" ) || b.Contains( "foot" ) || b.Contains( "ankle" ) ) return 1 << (left ? 10 : 12);
		return 1 << 0;
	}

	public bool ApplyTourniquet( out string message )
	{
		if ( ArterialWounds.Count == 0 )
		{
			message = "No arterial bleeding detected.";
			return false;
		}
		// Prefer limb artery over neck artery
		int idx = ArterialWounds.FindIndex( w => w.ArteryKey != "arteria" );
		if ( idx < 0 ) idx = 0;
		var target = ArterialWounds[idx];
		ArterialWounds.RemoveAt( idx );
		ClearArteryFlag( target.ArteryKey );
		ArterialCount = ArterialWounds.Count;
		if ( Player.IsValid() )
		{
			int tBit = target.ArteryKey switch
			{
				"arteria" => 1 << 0,
				"larmartery" => 1 << 1,
				"rarmartery" => 1 << 2,
				"llegartery" => 1 << 3,
				"rlegartery" => 1 << 4,
				_ => 0
			};
			if ( tBit != 0 ) Player.TourniquetMask |= tBit;
		}

		if ( target.ArteryKey == "arteria" )
		{
			// Iconic Z-City realism: tourniquet on neck stops bleeding AND suffocates you!
			O2Regen = 0f;
			LastDeathCause = "Neck tourniquet asphyxiation";
			message = "Applied tourniquet to the NECK... breathing cut off!";
		}
		else
		{
			bool isArm = target.ArteryKey?.Contains( "arm" ) ?? false;
			bool isLeft = target.ArteryKey is "larmartery" or "llegartery";
			int tqSeg = GetLimbSegmentLevel( target.BoneName, isArm );
			// Exact weapon_bandage_sh.lua:747-806: only close wounds on the tourniqueted bone and distal child bones
			Wounds.RemoveAll( w =>
			{
				if ( string.IsNullOrEmpty( w.BoneName ) ) return false;
				string b = w.BoneName.ToLowerInvariant();
				bool sideMatch = isLeft
					? (b.EndsWith( "_l" ) || b.Contains( "_l_" ) || b.Contains( "left" ))
					: (b.EndsWith( "_r" ) || b.Contains( "_r_" ) || b.Contains( "right" ));
				if ( !sideMatch ) return false;
				int wSeg = GetLimbSegmentLevel( b, isArm );
				return wSeg >= 0 && wSeg >= tqSeg;
			} );
			WoundCount = Wounds.Count;
			message = $"Tourniquet applied — stopped {(isArm ? "arm" : "leg")} arterial bleeding (limb restricted).";
		}
		if ( WoundCount == 0 && ArterialCount == 0 ) BleedRate = 0f;
		BroadcastOrgSound( "", ZSounds.Tourniquet, GetVisualCenter(), 0.85f, Game.Random.Float( 0.95f, 1.05f ), 1200f );
		return true;
	}

	/// <summary>Returns distal segment depth (0=upper/thigh, 1=forearm/calf, 2=hand/foot, -1=unrelated limb).</summary>
	private static int GetLimbSegmentLevel( string boneName, bool isArm )
	{
		if ( string.IsNullOrEmpty( boneName ) ) return 0;
		string b = boneName.ToLowerInvariant();
		if ( isArm )
		{
			if ( b.Contains( "hand" ) || b.Contains( "finger" ) || b.Contains( "wrist" ) ) return 2;
			if ( b.Contains( "forearm" ) || b.Contains( "arm_lower" ) || b.Contains( "ulna" ) ) return 1;
			if ( b.Contains( "upperarm" ) || b.Contains( "arm_upper" ) || b.Contains( "arm" ) ) return 0;
			return -1;
		}
		if ( b.Contains( "foot" ) || b.Contains( "ankle" ) || b.Contains( "toe" ) ) return 2;
		if ( b.Contains( "calf" ) || b.Contains( "leg_lower" ) || b.Contains( "knee" ) ) return 1;
		if ( b.Contains( "thigh" ) || b.Contains( "leg_upper" ) || b.Contains( "leg" ) ) return 0;
		return -1;
	}

	public bool ApplyMedicalItem( ZWeaponItem item, ZPlayer user, out string message )
	{
		message = "";
		if ( item is null ) return false;
		bool isDoc = user.IsValid() && user.Organism.IsValid() && user.Organism.IsDoctor;
		bool isSelf = user.IsValid() && user.Organism == this;
		string id = item.WeaponId;
		bool consumed = false;

		switch ( id )
		{
			case "weapon_bandage_sh":
			case "weapon_bigbandage_sh":
				float pool = item.MedPool;
				consumed = ApplyBandage( ref pool, isDoc, out message );
				item.MedPool = pool;
				break;

			case "weapon_tourniquet":
				if ( item.MedPool < 1f ) message = "Tourniquet is already used.";
				else if ( ApplyTourniquet( out message ) )
				{
					item.MedPool = 0f;
					consumed = true;
				}
				break;

			case "weapon_medkit_sh":
				// 5 modes: 0=Bandage(80), 1=Painkiller(1), 2=Tranexamic(10), 3=Tourniquet(1), 4=Needle(1)
				switch ( item.MedMode )
				{
					case 0:
						float bp = item.MedPool;
						consumed = ApplyBandage( ref bp, isDoc, out message );
						item.MedPool = bp;
						break;
					case 1:
						if ( item.MedSub1 > 0f && (isSelf || Otrub) )
						{
							item.MedSub1 = 0f;
							AnalgesiaAdd = Math.Min( AnalgesiaAdd + 0.3f, 4f );
							BroadcastOrgSound( SndMedkitPills, ZSounds.Pills, GetVisualCenter(), 0.8f, Game.Random.Float( 0.95f, 1.05f ), 1100f );
							message = "Took painkillers from medkit.";
							consumed = true;
						}
						else message = item.MedSub1 <= 0f ? "No painkillers left in medkit." : "Target must be unconscious to administer oral painkillers.";
						break;
					case 2:
						if ( item.MedSub2 > 0f && InternalBleed > InternalBleedHeal + 0.05f )
						{
							float need = InternalBleed - InternalBleedHeal;
							float costMul = isDoc ? 0.5f : 1f;
							float heal = Math.Min( need, item.MedSub2 / costMul );
							InternalBleedHeal += heal;
							item.MedSub2 = Math.Max( 0f, item.MedSub2 - heal * costMul );
							if ( item.MedSub2 < 0.01f ) item.MedSub2 = 0f;
							BroadcastRandomOrgSound( MedkitTranexamicSfx, ZSounds.Inject, GetVisualCenter(), 0.8f, 0.95f, 1.05f, 1100f );
							message = "Injected tranexamic acid — internal bleeding clotting.";
							consumed = true;
						}
						else message = item.MedSub2 <= 0f ? "No tranexamic acid left in medkit." : "No internal bleeding requiring tranexamic acid.";
						break;
					case 3:
						if ( item.MedSub3 <= 0f ) message = "No tourniquet left in medkit.";
						else if ( ApplyTourniquet( out message ) )
						{
							item.MedSub3 = 0f;
							consumed = true;
						}
						break;
					case 4:
						if ( item.MedSub4 > 0f )
						{
							item.MedSub4 = 0f;
							ApplyNeedle( out message );
							consumed = true;
						}
						else message = "No decompression needle left.";
						break;
				}
				break;

			case "weapon_morphine":
				if ( item.MedPool > 0.01f )
				{
					float dose = Math.Min( 0.25f, item.MedPool );
					item.MedPool = Math.Max( 0f, item.MedPool - dose );
					if ( item.MedPool < 0.01f ) item.MedPool = 0f;
					AnalgesiaAdd = Math.Min( AnalgesiaAdd + dose, 4f );
					if ( !isSelf && user.IsValid() && Player.IsValid() )
					{
						var uid = user.GameObject.Id;
						_opioidInjectedByUser[uid] = _opioidInjectedByUser.GetValueOrDefault( uid ) + dose;
						if ( _opioidInjectedByUser[uid] > 1.0f )
							ZGameManager.Current?.OnPlayerHarmed( Player, user.GameObject, dose * 10f, id );
					}
					BroadcastOrgSound( SndSyringeHiss, ZSounds.Inject, GetVisualCenter(), 0.72f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
					message = Analgesia + AnalgesiaAdd > 1.5f
						? $"Injected morphine ({MathF.Round( dose * 100 )}% dose) — WARNING: opioid overdose risk!"
						: $"Injected morphine ({MathF.Round( dose * 100 )}% dose).";
					consumed = true;
				}
				else message = "Syringe is empty.";
				break;

			case "weapon_fentanyl":
				if ( item.MedPool > 0.01f )
				{
					// High-potency synthetic opioid (20% per press; full syringe = lethal OD without Naloxone)
					float dose = Math.Min( 0.20f, item.MedPool );
					item.MedPool = Math.Max( 0f, item.MedPool - dose );
					if ( item.MedPool < 0.01f ) item.MedPool = 0f;
					float effAnalgesia = dose * 2.5f;
					AnalgesiaAdd = Math.Min( AnalgesiaAdd + effAnalgesia, 4f );
					if ( !isSelf && user.IsValid() && Player.IsValid() )
					{
						var uid = user.GameObject.Id;
						_opioidInjectedByUser[uid] = _opioidInjectedByUser.GetValueOrDefault( uid ) + effAnalgesia;
						if ( _opioidInjectedByUser[uid] > 1.0f )
							ZGameManager.Current?.OnPlayerHarmed( Player, user.GameObject, effAnalgesia * 10f, id );
					}
					BroadcastOrgSound( SndSyringeHiss, ZSounds.Inject, GetVisualCenter(), 0.72f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
					message = Analgesia + AnalgesiaAdd > 1.5f
						? $"Injected fentanyl ({MathF.Round( dose * 100 )}%) — DANGER: OPIOID OVERDOSE!"
						: $"Injected fentanyl ({MathF.Round( dose * 100 )}%) — potent analgesia (watch dosage!).";
					consumed = true;
				}
				else message = "Fentanyl syringe is empty.";
				break;

			case "weapon_adrenaline":
				if ( item.MedPool > 0f )
				{
					AdrenalineAdd = ZMath.Approach( AdrenalineAdd, 4f, item.MedPool * 4f );
					item.MedPool = 0f;
					BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.85f, Game.Random.Float( 0.95f, 1.05f ), 1100f );
					message = "Injected epinephrine! Heart racing!";
					consumed = true;
				}
				break;

			case "weapon_painkillers":
			case "weapon_painkillers_tpik":
				if ( item.MedPool <= 0f )
				{
					message = "Painkillers bottle is empty.";
				}
				else if ( isSelf || Otrub || (Player.IsValid() && (Player.Fake?.IsFaked ?? false)) )
				{
					float potency = id == "weapon_painkillers_tpik" ? 0.3f : 0.4f;
					AnalgesiaAdd = Math.Min( AnalgesiaAdd + item.MedPool * potency, 4f );
					item.MedPool = 0f;
					BroadcastOrgSound( "", ZSounds.Pills, GetVisualCenter(), 0.8f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
					message = "Swallowed painkillers.";
					consumed = true;
				}
				else message = "Target must be downed or unconscious to administer painkillers.";
				break;

			case "weapon_naloxone":
				if ( item.MedPool > 0f )
				{
					NaloxoneAdd = Math.Min( NaloxoneAdd + item.MedPool, 1f );
					item.MedPool = 0f;
					BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.85f, Game.Random.Float( 0.95f, 1.05f ), 1100f );
					message = "Administered naloxone — reversing opioid overdose.";
					consumed = true;
				}
				break;

			case "weapon_mannitol":
				if ( item.MedPool > 0f )
				{
					Mannitol = ZMath.Approach( Mannitol, 4f, item.MedPool * 2f );
					item.MedPool = 0f;
					BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.85f, Game.Random.Float( 0.95f, 1.05f ), 1100f );
					message = "Administered mannitol — reducing intracranial pressure.";
					consumed = true;
				}
				break;

			case "weapon_betablock":
				if ( item.MedPool > 0f )
				{
					AdrenalineAdd = ZMath.Approach( AdrenalineAdd, -4f, item.MedPool * 2f );
					item.MedPool = 0f;
					BroadcastOrgSound( "", ZSounds.Pills, GetVisualCenter(), 0.8f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
					message = "Took beta-blockers — calming heart rate.";
					consumed = true;
				}
				break;

			case "weapon_needle":
				if ( item.MedPool > 0f )
				{
					item.MedPool = 0f;
					ApplyNeedle( out message );
					consumed = true;
				}
				break;

			case "weapon_thiamine":
				if ( item.MedPool > 0f )
				{
					Thiamine = 1f;
					item.MedPool = 0f;
					BroadcastOrgSound( "", ZSounds.Pills, GetVisualCenter(), 0.8f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
					message = "Took thiamine — accelerated organ recovery.";
					consumed = true;
				}
				break;

			case "weapon_bloodbag":
				// MedMode 0 = Give (vel² < 1000), 1 = Take (vel² < 25); ModeFlag != 0 tracks FurryInfected taint
				float velSqr = Player.IsValid() ? Player.GetVelocity().LengthSquared : 0f;
				if ( item.MedMode == 0 )
				{
					if ( item.MedPool <= 0.001f )
					{
						message = "Blood bag is empty. Press [R] to switch to Draw mode.";
					}
					else if ( velSqr >= 1000f )
					{
						message = "Target is moving too fast to transfuse.";
					}
					else
					{
						bool compat = ZMath.IsBloodCompatible( item.BloodBagType, BloodType );
						if ( compat && Blood >= 5199f )
						{
							message = "Blood volume is already full.";
						}
						else
						{
							bool freshStick = item.MedPool >= 0.99f;
							float pulseScale = Math.Max( Pulse / 70f, 0.3f );
							float take = Math.Min( 0.5f * pulseScale, item.MedPool );
							float mlPerUnit = compat ? 500f : 200f;
							float oldBlood = Blood;
							Blood = Math.Min( Blood + take * mlPerUnit, 5200f );
							float actualMl = Blood - oldBlood;
							float actualUsed = compat ? (actualMl / mlPerUnit) : Math.Max( actualMl / mlPerUnit, Math.Min( take, 0.1f ) );
							item.MedPool = Math.Max( 0f, item.MedPool - actualUsed );
							if ( item.MedPool <= 0.001f ) { item.MedPool = 0f; item.ModeFlag = 0; }
							if ( !compat )
							{
								// Exact weapon_bloodbag.lua:189: incompatible blood ALWAYS adds hemolytic shock regardless of blood cap
								HemotransfusionShock += take;
								message = $"INCOMPATIBLE BLOOD ({ZMath.BloodTypeName( item.BloodBagType )} -> {ZMath.BloodTypeName( BloodType )})! Hemolytic shock!";
							}
							else
							{
								message = $"Transfused {MathF.Round( actualMl )} ml of {ZMath.BloodTypeName( item.BloodBagType )} blood.";
							}
							if ( (item.BloodBagType == ZBloodType.CNeg || item.ModeFlag != 0) && actualMl > 0f && Player?.PlayerClass != ZPlayerClassId.Furry )
								FurryInfected = true;
							var bPos = GetVisualCenter();
							if ( freshStick ) BroadcastOrgSound( SndBloodbagSpear, "", bPos, 0.75f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
							BroadcastRandomOrgSound( BloodbagLoops, ZSounds.Inject, bPos, 0.8f, 0.95f, 1.05f, 1100f );
							consumed = true;
						}
					}
				}
				else
				{
					if ( velSqr >= 25f )
					{
						message = "Hold completely still to draw blood.";
					}
					else if ( Alive && Blood > 2000f && item.MedPool < 0.99f && (item.MedPool <= 0.01f || item.BloodBagType == BloodType) )
					{
						bool freshStick = item.MedPool <= 0.01f;
						float pulseScale = Math.Max( Pulse / 70f, 0.3f );
						float draw = Math.Min( 0.5f * pulseScale, 1f - item.MedPool );
						item.BloodBagType = BloodType;
						if ( FurryInfected || Player?.PlayerClass == ZPlayerClassId.Furry ) item.ModeFlag = 1;
						item.MedPool = Math.Min( 1f, item.MedPool + draw );
						// Exact weapon_bloodbag.lua:160: can drain donor down to 0
						Blood = Math.Max( Blood - draw * 500f, 0f );
						var bPos = GetVisualCenter();
						if ( freshStick ) BroadcastOrgSound( SndBloodbagSpear, "", bPos, 0.75f, Game.Random.Float( 0.95f, 1.05f ), 1000f );
						BroadcastRandomOrgSound( BloodbagLoops, ZSounds.Inject, bPos, 0.8f, 0.95f, 1.05f, 1100f );
						message = $"Drew {MathF.Round( draw * 500 )} ml of {ZMath.BloodTypeName( BloodType )} blood.";
						consumed = true;
					}
					else message = "Cannot draw blood (low donor blood, bag full, or type mismatch).";
				}
				break;

			case "weapon_fury13":
				if ( item.MedPool > 0f )
				{
					item.MedPool = 0f;
					if ( Noradrenaline >= 0.4f ) { LastDeathCause = "Fury-13/16 lethal reaction"; KillOrganism( true ); message = "HEAD EXPLODED!"; }
					else if ( Player?.PlayerClass == ZPlayerClassId.Furry || FurryInfected )
					{
						O2CurRegen = 0f;
						O2Regen = 0f;
						if ( Poison4Start <= 0f ) Poison4Start = Time.Now;
						InternalBleed += 10f;
						BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.9f, Game.Random.Float( 0.75f, 0.90f ), 1200f );
						message = "Fury-13 reacted violently with infection!";
					}
					else { Berserk += 2f; BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.9f, Game.Random.Float( 0.75f, 0.90f ), 1200f ); message = "FURY-13 INJECTED! UNSTOPPABLE RAGE!"; }
					consumed = true;
				}
				break;

			case "weapon_fury16":
				if ( item.MedPool > 0f )
				{
					item.MedPool = 0f;
					if ( Berserk >= 0.4f ) { LastDeathCause = "Fury-13/16 lethal reaction"; KillOrganism( true ); message = "HEAD EXPLODED!"; }
					else { Noradrenaline += 1.25f; BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.9f, Game.Random.Float( 1.15f, 1.20f ), 1200f ); message = "FURY-16 INJECTED! PURE HYPER-STIMULATION!"; }
					consumed = true;
				}
				break;

			case "weapon_bigconsumable":
			case "weapon_bigconsumable_tpik":
			case "weapon_smallconsumable":
			case "weapon_smallconsumable_tpik":
			case "weapon_pluviska":
				if ( id.Contains( "big" ) && !isSelf )
				{
					message = "Can only eat large rations yourself.";
					break;
				}
				if ( item.MedPool > 0f )
				{
					float bite = id.Contains( "big" ) ? 5f : id.Contains( "pluv" ) ? 0.5f : 2.0f;
					item.MedPool = Math.Max( 0f, item.MedPool - 1f );
					Satiety = Math.Min( Satiety + bite, 100f );
					BroadcastRandomOrgSound( FoodEatSfx, ZSounds.EatDrink, GetVisualCenter() + Vector3.Up * 14f, 0.8f, 0.95f, 1.05f, 1000f );
					message = "Ate a bite. Feels a bit better.";
					consumed = true;
				}
				break;
		}

		if ( consumed && item.CurarePoisoned )
		{
			if ( Poison4Start <= 0f ) Poison4Start = Time.Now;
			item.CurarePoisoned = false;
		}

		if ( consumed && item.KcnPotency > 0f )
		{
			if ( PoisonKcnStart <= 0f ) PoisonKcnStart = Time.Now;
			PoisonKcnPotency += item.KcnPotency;
			item.KcnPotency = 0f;
		}

		return consumed;
	}

	private void ApplyNeedle( out string message )
	{
		Needle = 1f;
		if ( LungLPuncture < 0.99f && LungRPuncture < 0.99f )
		{
			if ( Game.Random.Int( 0, 1 ) == 0 ) LungLPuncture = 1f; else LungRPuncture = 1f;
			message = "Stabbed decompression needle into a healthy lung... oops!";
		}
		else
		{
			message = "Decompressed chest cavity — pneumothorax relieved!";
		}
		BroadcastOrgSound( "", ZSounds.Inject, GetVisualCenter(), 0.85f, Game.Random.Float( 0.95f, 1.05f ), 1100f );
	}

	public string PerformCpr( bool isDoctor )
	{
		if ( Superfighter || BerserkActive ) return "They're far too hopped up for CPR.";
		BroadcastRandomOrgSound( BodyImpactSoft, ZSounds.CprCompress, GetVisualCenter(), 0.85f, 0.95f, 1.05f, 1000f );
		if ( HeadAmputated ) return "I don't think CPR would help here...";
		if ( !Alive ) return "Compressing chest... body is unresponsive.";
		Pulse = Math.Min( Pulse + (isDoctor ? 10f : 5f), 70f );
		CO = ZMath.Approach( CO, 0f, isDoctor ? 2f : 1f );
		CORegen = ZMath.Approach( CORegen, 0f, isDoctor ? 2f : 1f );
		if ( Game.Random.Int( 1, 3 ) == 1 ) LungsFunction = true;
		if ( !isDoctor && Game.Random.Int( 1, 50 ) == 1 )
		{
			// Exact weapon_hands_sh.lua:1069 -> chest(5) = DamageBone(5/4=1.25) + 5 pain + 5 shock
			DamageBone( "chest", 1.25f, 0.1f, true, 1f );
			PainAdd = Math.Min( PainAdd + 5f, 150f );
			Shock = Math.Min( Shock + 5f, 70f );
			BroadcastRandomBoneCrack( GetVisualCenter(), 0.9f );
		}
		if ( HeartStop && Pulse > 15f )
		{
			HeartStop = false;
			HeartStopTime = 0f;
			return "CPR compression — pulse is back!";
		}
		return "Performing chest compressions...";
	}

	public string BuildForensicReport()
	{
		if ( CantCheckPulse || HeadAmputated ) return "Cannot read pulse.";
		if ( Alive && !HeartStop && Heartbeat > 30f )
			BroadcastOrgSound( "", ZSounds.Heartbeat, GetVisualCenter(), 0.7f, 0.60f, 110f );
		string pulseStr = HeartStop || !Alive ? "No pulse."
			: Pulse < 20f ? "Barely detectable pulse."
			: Pulse <= 50f ? "Weak, low pulse."
			: Heartbeat > 115f ? "High, racing pulse."
			: "Normal pulse.";

		float coldAge = Time.Now - LastHeartbeatTime;
		string warmth = coldAge < 60f ? "Body is warm." : coldAge <= 180f ? "Body is slightly warm." : "Body is cold (dead awhile).";
		string pallor = Blood < 3500f ? " Skin is pale." : "";
		string bleed = BleedRate > 10f ? " Bleeding profusely." : BleedRate > 5f ? " Bleeding moderately." : BleedRate > 0.1f ? " Bleeding slightly." : "";
		string art = ArterialCount > 0 ? " ARTERIAL SPURTING!" : "";

		var wounds = new List<string>();
		if ( BulletWounds > 0 ) wounds.Add( $"{BulletWounds} gunshot" );
		if ( StabWounds > 0 ) wounds.Add( $"{StabWounds} stab" );
		if ( SlashWounds > 0 ) wounds.Add( $"{SlashWounds} slash" );
		if ( Bruises > 0 ) wounds.Add( $"{Bruises} blunt" );
		if ( Burns > 0 ) wounds.Add( "burns" );
		if ( ExplosionWounds > 0 ) wounds.Add( "blast trauma" );
		string wStr = wounds.Count > 0 ? $" Wounds: {string.Join( ", ", wounds )}." : " No visible wounds.";
		return $"{pulseStr} {warmth}{pallor}{bleed}{art}{wStr}";
	}

	public bool TryFixDislocation( ZDislocationPart part, ZPlayer fixer, out string message )
	{
		message = "";
		if ( !fixer.IsValid() || !fixer.Organism.IsValid() || !fixer.Organism.Alive || fixer.Organism.Otrub || !fixer.Organism.CanMove || !fixer.Organism.CanMoveHead || fixer.Organism.Pain > 60f )
		{
			message = "Too injured to set a dislocation.";
			return false;
		}
		if ( Time.Now < fixer.Organism.NextDislocationTry )
		{
			message = "Wait a moment before trying again.";
			return false;
		}
		bool has = part switch
		{
			ZDislocationPart.Leg => LLegDislocation || RLegDislocation,
			ZDislocationPart.Arm => LArmDislocation || RArmDislocation,
			ZDislocationPart.Jaw => JawDislocation,
			_ => false
		};
		if ( !has ) { message = "No dislocation there."; return false; }

		bool other = fixer.Organism != this;
		fixer.Organism.NextDislocationTry = Time.Now + Math.Max( 0.6f, fixer.Organism.Pain / 30f );
		float threshold = 97f
			+ (other ? fixer.Organism.Pain : 0f)
			- (Analgesia * 50f)
			- (other ? 30f : 0f)
			- fixer.Organism.DislocationTries * 10f
			- (fixer.Organism.IsDoctor ? 100f : 0f)
			- (!other && (fixer.IsCrouching || (fixer.Fake?.IsFaked ?? false)) ? 10f : 0f);

		if ( Game.Random.Float( 0f, 100f ) > threshold )
		{
			if ( part == ZDislocationPart.Leg ) { if ( LLegDislocation ) LLegDislocation = false; else RLegDislocation = false; }
			else if ( part == ZDislocationPart.Arm ) { if ( LArmDislocation ) LArmDislocation = false; else RArmDislocation = false; }
			else JawDislocation = false;
			PainAdd = Math.Min( PainAdd + 5f * Game.Random.Int( 1, 3 ), 150f );
			FearAdd = Math.Min( FearAdd + 0.1f, 3f );
			fixer.Organism.DislocationTries = 0;
			BroadcastOrgSound( SndDislocPop, ZSounds.BoneCrack, GetVisualCenter(), 0.72f, Game.Random.Float( 0.95f, 1.05f ), 1100f );
			message = "Popped the joint back into place!";
			return true;
		}
		else
		{
			fixer.Organism.DislocationTries++;
			PainAdd = Math.Min( PainAdd + 15f * Game.Random.Int( 1, 3 ), 150f );
			FearAdd = Math.Min( FearAdd + 0.3f, 3f );
			BroadcastRandomOrgSound( BodyImpactSoft, ZSounds.RagdollFall, GetVisualCenter(), 0.68f, 0.95f, 1.05f, 1000f );
			if ( !fixer.Organism.IsDoctor && Game.Random.Int( 1, 5 ) == 1 )
			{
				// Exact sv_organism.lua:799-804: 50 DMG_CLUB on limb -> cleanly snaps bone to 1.0 + 55 pain + leg LightStun(2)
				string failKey = part == ZDislocationPart.Leg
					? (LLegDislocation ? "lleg" : "rleg")
					: part == ZDislocationPart.Arm
						? (LArmDislocation ? "larm" : "rarm")
						: null;
				if ( failKey is not null && GetBoneValue( failKey ) < 1f && !IsLimbAmputated( failKey ) )
				{
					SetBoneValue( failKey, 1f );
					PainAdd = Math.Min( PainAdd + 55f, 150f );
					AddNaturalAdrenaline( 1f );
					FearAdd = Math.Min( FearAdd + 0.5f, 3f );
					BroadcastRandomBoneCrack( GetVisualCenter(), 0.95f );
					if ( part == ZDislocationPart.Leg )
					{
						Immobilization = Math.Min( Immobilization + 25f, 30f );
						LightStunPlayer( 2f );
					}
					message = $"Failed to set the dislocation — SNAPPED THE {(part == ZDislocationPart.Leg ? "LEG" : "ARM")}!";
					return false;
				}
			}
			message = "Failed to set the dislocation — sharp pain!";
			return false;
		}
	}
}

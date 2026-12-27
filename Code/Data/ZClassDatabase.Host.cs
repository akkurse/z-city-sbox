namespace ZCity;

public static class ZLootTables
{
	public readonly record struct LootEntry( float Weight, string Kind, string Id, int Amount = 1 );
	public readonly record struct LootTier( float Weight, LootEntry[] Entries );

	// Standard GitHub ammo pool for "*ammo*" rolls (sv_lootspawn.lua)
	private static readonly (string Ammo, int Amount)[] GitHubAmmoPool =
	[
		("9x19 mm Parabellum", 18),
		("5.56x45 mm", 20),
		("7.62x39 mm", 20),
		("5.45x39 mm", 20),
		("12/70 gauge", 8),
		("12/70 Slug", 8),
		(".45 ACP", 16),
		(".357 Magnum", 12),
		("4.6x30 mm", 20),
		("7.62x51 mm", 10),
		("7.62x54 mm", 10),
		(".22 Long Rifle", 24),
		(".50 Action Express", 10)
	];

	// Exact sv_homicide.lua:136-163 (MODE.LootTableStandard — Standard, WildWest, GunFreeZone: ZERO guns, ZERO armor, ZERO grenades)
	private static readonly LootTier[] HomicideStandardTiers =
	[
		new( 65f, [
			new( 15f, "weapon", "weapon_smallconsumable" ),
			new( 12f, "weapon", "weapon_bigconsumable" ),
			new( 8f,  "weapon", "weapon_tourniquet" ),
			new( 8f,  "weapon", "weapon_bandage_sh" ),
			new( 7f,  "weapon", "weapon_ducttape" ),
			new( 6f,  "weapon", "weapon_painkillers" ),
			new( 5f,  "weapon", "weapon_bloodbag" ),
			new( 1f,  "weapon", "weapon_matches" )
		] ),
		new( 35f, [
			new( 1.00f, "weapon", "weapon_hammer" ),
			new( 1.00f, "weapon", "weapon_brick" ),
			new( 1.00f, "weapon", "weapon_pocketknife" ),
			new( 0.32f, "weapon", "weapon_bat" ),
			new( 0.30f, "weapon", "weapon_leadpipe" ),
			new( 0.15f, "weapon", "weapon_hg_extinguisher" ),
			new( 0.14f, "weapon", "weapon_hg_crowbar" ),
			new( 0.12f, "weapon", "weapon_hatchet" ),
			new( 0.10f, "weapon", "weapon_hg_axe" ),
			new( 0.09f, "weapon", "weapon_hg_sledgehammer" ),
			new( 0.07f, "weapon", "weapon_hg_machete" )
		] )
	];

	// Exact sv_homicide.lua:26-134 (MODE.LootTable — State of Emergency)
	private static readonly LootTier[] HomicideSoeTiers =
	[
		new( 40f, [
			new( 15f,   "weapon", "weapon_smallconsumable" ),
			new( 12f,   "weapon", "weapon_bigconsumable" ),
			new( 8f,    "weapon", "weapon_tourniquet" ),
			new( 8f,    "weapon", "weapon_bandage_sh" ),
			new( 7f,    "weapon", "weapon_ducttape" ),
			new( 6f,    "weapon", "weapon_painkillers" ),
			new( 5f,    "weapon", "weapon_bloodbag" ),
			new( 4f,    "weapon", "weapon_walkie_talkie" ),
			new( 3f,    "weapon", "weapon_bigbandage_sh" ),
			new( 2f,    "weapon", "weapon_medkit_sh" ),
			new( 1f,    "weapon", "weapon_matches" ),
			new( 0.2f,  "weapon", "weapon_morphine" ),
			new( 0.2f,  "weapon", "weapon_mannitol" ),
			new( 0.5f,  "weapon", "weapon_naloxone" ),
			new( 0.1f,  "weapon", "weapon_fentanyl" ),
			new( 0.9f,  "weapon", "weapon_betablock" ),
			new( 0.5f,  "weapon", "weapon_adrenaline" ),
			new( 0.65f, "armor",  "mask2" ),
			new( 0.27f, "armor",  "helmet2" )
		] ),
		new( 20f, [
			new( 12f,   "weapon", "weapon_hammer" ),
			new( 6f,    "weapon", "weapon_brick" ),
			new( 10f,   "weapon", "weapon_pocketknife" ),
			new( 4f,    "weapon", "weapon_bat" ),
			new( 4f,    "weapon", "weapon_leadpipe" ),
			new( 3f,    "weapon", "weapon_hg_extinguisher" ),
			new( 2f,    "weapon", "weapon_hg_crowbar" ),
			new( 1f,    "weapon", "weapon_hatchet" ),
			new( 0.9f,  "weapon", "weapon_hg_axe" ),
			new( 0.5f,  "weapon", "weapon_hg_machete" ),
			new( 0.4f,  "weapon", "weapon_hg_sledgehammer" ),
			new( 0.13f, "weapon", "weapon_hg_spear" ),
			new( 0.13f, "weapon", "weapon_hg_spear_pro" )
		] ),
		new( 11f, [
			new( 7f, "armor", "helmet7" ),
			new( 5f, "armor", "vest7" ),
			new( 8f, "armor", "helmet2" )
		] ),
		new( 9f, [
			new( 15f,  "weapon", "weapon_mp-80" ),
			new( 8f,   "weapon", "weapon_makarov" ),
			new( 4f,   "weapon", "weapon_revolver2" ),
			new( 4f,   "weapon", "weapon_px4beretta" ),
			new( 3.5f, "weapon", "weapon_m1911" ),
			new( 3f,   "weapon", "weapon_m9beretta" ),
			new( 2f,   "weapon", "weapon_fn45" )
		] ),
		new( 6f, [
			new( 9f, "weapon", "weapon_hk_usp" ),
			new( 9f, "weapon", "weapon_glock17" ),
			new( 9f, "weapon", "weapon_cz75" ),
			new( 9f, "weapon", "weapon_px4beretta" ),
			new( 6f, "weapon", "weapon_deagle" ),
			new( 6f, "weapon", "weapon_colt9mm" ),
			new( 5f, "weapon", "weapon_doublebarrel_short" ),
			new( 5f, "weapon", "weapon_doublebarrel" ),
			new( 4f, "weapon", "weapon_flintlock" )
		] ),
		new( 4f, [
			new( 5f, "armor", "vest3" ),
			new( 5f, "armor", "helmet1" ),
			new( 2f, "armor", "vest4" ),
			new( 2f, "armor", "helmet5" )
		] ),
		new( 2f, [
			new( 4f, "weapon", "weapon_remington870" ),
			new( 4f, "weapon", "weapon_hg_molotov_tpik" ),
			new( 4f, "weapon", "weapon_hg_pipebomb_tpik" ),
			new( 3f, "weapon", "weapon_mini14" ),
			new( 3f, "weapon", "weapon_kar98" ),
			new( 3f, "weapon", "weapon_ar_pistol" ),
			new( 3f, "weapon", "weapon_draco" ),
			new( 3f, "weapon", "weapon_mp5" ),
			new( 3f, "weapon", "weapon_m16a2" ),
			new( 2f, "weapon", "weapon_mp7" ),
			new( 2f, "weapon", "weapon_sks" ),
			new( 2f, "weapon", "weapon_ar15" ),
			new( 2f, "weapon", "weapon_ac556" ),
			new( 2f, "weapon", "weapon_vpo136" ),
			new( 1f, "weapon", "weapon_musket" ),
			new( 1f, "weapon", "weapon_sr25" )
		] )
	];

	// Exact sv_defense_config.lua:83-131 (DEFENSE_LOOTTABLE)
	private static readonly LootTier[] DefenseTiers =
	[
		new( 30f, [
			new( 4f, "weapon", "weapon_leadpipe" ),
			new( 3f, "weapon", "weapon_hg_crowbar" ),
			new( 2f, "weapon", "weapon_tomahawk" ),
			new( 2f, "weapon", "weapon_hatchet" ),
			new( 1f, "weapon", "weapon_hg_axe" )
		] ),
		new( 50f, [
			new( 9f, "ammo",   "*ammo*" ),
			new( 9f, "weapon", "weapon_hk_usp" ),
			new( 8f, "weapon", "weapon_revolver357" ),
			new( 8f, "weapon", "weapon_deagle" ),
			new( 8f, "weapon", "weapon_doublebarrel_short" ),
			new( 8f, "weapon", "weapon_doublebarrel" ),
			new( 8f, "weapon", "weapon_remington870" ),
			new( 8f, "weapon", "weapon_glock18c" ),
			new( 7f, "weapon", "weapon_mp5" ),
			new( 6f, "weapon", "weapon_xm1014" ),
			new( 6f, "armor",  "vest3" ),
			new( 5f, "armor",  "helmet1" ),
			new( 5f, "weapon", "weapon_mp7" ),
			new( 5f, "weapon", "weapon_sks" ),
			new( 5f, "armor",  "vest4" ),
			new( 5f, "weapon", "weapon_hg_molotov_tpik" ),
			new( 5f, "weapon", "weapon_hg_pipebomb_tpik" ),
			new( 5f, "weapon", "weapon_claymore" ),
			new( 5f, "weapon", "weapon_hg_f1_tpik" ),
			new( 5f, "weapon", "weapon_traitor_ied" ),
			new( 5f, "weapon", "weapon_hg_slam" ),
			new( 5f, "weapon", "weapon_hg_legacy_grenade_impact" ),
			new( 5f, "weapon", "weapon_hg_grenade_tpik" ),
			new( 5f, "weapon", "weapon_ptrd" ),
			new( 5f, "weapon", "weapon_akm" ),
			new( 5f, "weapon", "weapon_pkm" ),
			new( 5f, "weapon", "weapon_hk21" ),
			new( 5f, "weapon", "weapon_hg_crossbow" ),
			new( 5f, "weapon", "weapon_m98b" ),
			new( 5f, "weapon", "weapon_hg_rpg" ),
			new( 5f, "weapon", "weapon_sr25" )
		] )
	];

	// Exact sfd/sv_sfd.lua:95-141 (Superfighters MODE.LootTable — PKM/HK21 commented out in GitHub)
	private static readonly LootTier[] SfdTiers =
	[
		new( 50f, [
			new( 4f, "weapon", "weapon_leadpipe" ),
			new( 3f, "weapon", "weapon_hg_crowbar" ),
			new( 2f, "weapon", "weapon_tomahawk" ),
			new( 2f, "weapon", "weapon_hatchet" ),
			new( 1f, "weapon", "weapon_hg_axe" ),
			new( 1f, "weapon", "weapon_hg_crossbow" )
		] ),
		new( 50f, [
			new( 9f, "ammo",   "*ammo*" ),
			new( 9f, "weapon", "weapon_hk_usp" ),
			new( 8f, "weapon", "weapon_revolver357" ),
			new( 8f, "weapon", "weapon_deagle" ),
			new( 8f, "weapon", "weapon_doublebarrel_short" ),
			new( 8f, "weapon", "weapon_doublebarrel" ),
			new( 8f, "weapon", "weapon_remington870" ),
			new( 8f, "weapon", "weapon_glock18c" ),
			new( 7f, "weapon", "weapon_mp5" ),
			new( 6f, "weapon", "weapon_xm1014" ),
			new( 6f, "armor",  "vest3" ),
			new( 5f, "armor",  "helmet1" ),
			new( 5f, "weapon", "weapon_mp7" ),
			new( 5f, "weapon", "weapon_sks" ),
			new( 5f, "armor",  "vest4" ),
			new( 5f, "weapon", "weapon_hg_molotov_tpik" ),
			new( 5f, "weapon", "weapon_hg_pipebomb_tpik" ),
			new( 5f, "weapon", "weapon_claymore" ),
			new( 5f, "weapon", "weapon_hg_f1_tpik" ),
			new( 5f, "weapon", "weapon_traitor_ied" ),
			new( 5f, "weapon", "weapon_hg_slam" ),
			new( 5f, "weapon", "weapon_hg_legacy_grenade_impact" ),
			new( 5f, "weapon", "weapon_hg_grenade_tpik" ),
			new( 5f, "weapon", "weapon_ptrd" ),
			new( 5f, "weapon", "weapon_akm" ),
			new( 5f, "weapon", "weapon_m98b" ),
			new( 2f, "weapon", "weapon_hg_rpg" ),
			new( 3f, "weapon", "weapon_sr25" )
		] )
	];

	// Exact coop/sv_coop.lua:57-117 (Civilian Tier [1] & Rebel Tier [2])
	private static readonly LootEntry[] CoopCivEntries =
	[
		new( 4f, "ammo",   "9x19 mm Parabellum", 30 ),
		new( 3f, "ammo",   "4.6x30 mm", 30 ),
		new( 3f, "weapon", "weapon_bigconsumable" ),
		new( 3f, "weapon", "weapon_painkillers" ),
		new( 3f, "weapon", "weapon_bigbandage_sh" ),
		new( 2f, "weapon", "weapon_medkit_sh" ),
		new( 2f, "weapon", "weapon_bloodbag" ),
		new( 1f, "weapon", "weapon_mini14" ),
		new( 1f, "ammo",   "5.56x45 mm", 30 ),
		new( 1f, "weapon", "weapon_m16a2" )
	];

	private static readonly LootEntry[] CoopRebelEntries =
	[
		new( 9f, "ammo",   "9x19 mm Parabellum", 30 ),
		new( 9f, "ammo",   "4.6x30 mm", 30 ),
		new( 9f, "ammo",   "12/70 gauge", 12 ),
		new( 9f, "ammo",   "12/70 Slug", 12 ),
		new( 9f, "ammo",   ".357 Magnum", 12 ),
		new( 7f, "ammo",   "7.62x39 mm", 30 ),
		new( 7f, "ammo",   "5.45x39 mm", 30 ),
		new( 8f, "weapon", "weapon_bigconsumable" ),
		new( 7f, "weapon", "weapon_painkillers" ),
		new( 6f, "weapon", "weapon_bigbandage_sh" ),
		new( 5f, "weapon", "weapon_morphine" ),
		new( 5f, "weapon", "weapon_naloxone" ),
		new( 4f, "weapon", "weapon_mannitol" ),
		new( 9f, "weapon", "weapon_hk_usp" ),
		new( 8f, "weapon", "weapon_revolver357" ),
		new( 6f, "weapon", "weapon_spas12" ),
		new( 5f, "weapon", "weapon_mp7" ),
		new( 5f, "weapon", "weapon_osipr" ),
		new( 2f, "weapon", "weapon_ash12" ),
		new( 4f, "weapon", "weapon_akm" ),
		new( 3f, "weapon", "weapon_rpk" ),
		new( 1f, "weapon", "weapon_ptrd" ),
		new( 2f, "weapon", "weapon_hg_rpg" ),
		new( 6f, "armor",  "vest3" ),
		new( 5f, "armor",  "helmet1" ),
		new( 5f, "armor",  "vest4" ),
		new( 5f, "weapon", "weapon_hg_molotov_tpik" ),
		new( 5f, "weapon", "weapon_hg_pipebomb_tpik" ),
		new( 5f, "weapon", "weapon_hg_hl2nade_tpik" ),
		new( 5f, "weapon", "weapon_hg_slam" )
	];

	// Exact pathowogen/sv_uwu.lua:671-779 (MODE.LootTable)
	private static readonly LootTier[] PathowogenTiers =
	[
		new( 30f, [
			new( 15f,   "weapon", "weapon_smallconsumable" ),
			new( 12f,   "weapon", "weapon_bigconsumable" ),
			new( 8f,    "weapon", "weapon_tourniquet" ),
			new( 8f,    "weapon", "weapon_bandage_sh" ),
			new( 7f,    "weapon", "weapon_ducttape" ),
			new( 6f,    "weapon", "weapon_painkillers" ),
			new( 5f,    "weapon", "weapon_bloodbag" ),
			new( 5f,    "weapon", "weapon_hammer" ),
			new( 4f,    "weapon", "weapon_walkie_talkie" ),
			new( 2f,    "weapon", "weapon_pocketknife" ),
			new( 2f,    "weapon", "weapon_medkit_sh" ),
			new( 1f,    "weapon", "weapon_bat" ),
			new( 1f,    "weapon", "weapon_leadpipe" ),
			new( 0.65f, "weapon", "weapon_hg_extinguisher" ),
			new( 0.65f, "armor",  "mask2" ),
			new( 1f,    "weapon", "weapon_matches" ),
			new( 0.5f,  "weapon", "weapon_hg_crowbar" ),
			new( 0.4f,  "weapon", "weapon_tomahawk" ),
			new( 0.4f,  "weapon", "weapon_hatchet" ),
			new( 0.4f,  "weapon", "weapon_hg_spear" ),
			new( 0.25f, "weapon", "weapon_hg_axe" ),
			new( 0.25f, "weapon", "weapon_hg_sledgehammer" ),
			new( 0.27f, "armor",  "helmet2" )
		] ),
		new( 16f, [
			new( 8f,    "ammo",   "*ammo*" ),
			new( 15f,   "weapon", "weapon_mp-80" ),
			new( 10f,   "weapon", "weapon_makarov" ),
			new( 9f,    "weapon", "weapon_hk_usp" ),
			new( 9f,    "weapon", "weapon_glock17" ),
			new( 9f,    "weapon", "weapon_cz75" ),
			new( 9f,    "weapon", "weapon_px4beretta" ),
			new( 9f,    "weapon", "weapon_m9beretta" ),
			new( 7f,    "weapon", "weapon_browninghp" ),
			new( 7f,    "weapon", "weapon_fn45" ),
			new( 7f,    "weapon", "weapon_pm9" ),
			new( 7f,    "weapon", "weapon_tec9" ),
			new( 7f,    "weapon", "weapon_revolver2" ),
			new( 6f,    "weapon", "weapon_deagle" ),
			new( 6f,    "weapon", "weapon_colt9mm" ),
			new( 5f,    "weapon", "weapon_doublebarrel_short" ),
			new( 5f,    "armor",  "vest7" ),
			new( 8f,    "armor",  "helmet2" ),
			new( 0.3f,  "weapon", "weapon_smallconsumable" ),
			new( 0.25f, "weapon", "weapon_bigconsumable" ),
			new( 0.24f, "weapon", "weapon_walkie_talkie" ),
			new( 0.23f, "weapon", "weapon_painkillers" ),
			new( 0.2f,  "weapon", "weapon_medkit_sh" ),
			new( 0.2f,  "weapon", "weapon_morphine" ),
			new( 0.2f,  "weapon", "weapon_mannitol" ),
			new( 0.2f,  "weapon", "weapon_naloxone" ),
			new( 0.2f,  "weapon", "weapon_fentanyl" ),
			new( 0.2f,  "weapon", "weapon_betablock" ),
			new( 0.2f,  "weapon", "weapon_adrenaline" ),
			new( 0.15f, "weapon", "weapon_hg_crowbar" ),
			new( 0.15f, "weapon", "weapon_hatchet" ),
			new( 0.1f,  "weapon", "weapon_hg_axe" ),
			new( 0.1f,  "weapon", "weapon_hg_sledgehammer" )
		] ),
		new( 8f, [
			new( 5f, "weapon", "weapon_doublebarrel" ),
			new( 4f, "weapon", "weapon_remington870" ),
			new( 4f, "weapon", "weapon_glock18c" ),
			new( 4f, "weapon", "weapon_skorpion" ),
			new( 4f, "weapon", "weapon_mac11" ),
			new( 4f, "weapon", "weapon_uzi" ),
			new( 4f, "weapon", "weapon_tmp" ),
			new( 4f, "weapon", "weapon_hg_molotov_tpik" ),
			new( 4f, "weapon", "weapon_hg_pipebomb_tpik" ),
			new( 3f, "weapon", "weapon_kar98" ),
			new( 3f, "weapon", "weapon_ar_pistol" ),
			new( 3f, "weapon", "weapon_draco" ),
			new( 3f, "weapon", "weapon_mp5" ),
			new( 3f, "armor",  "vest3" ),
			new( 3f, "armor",  "helmet1" ),
			new( 2f, "weapon", "weapon_mp7" ),
			new( 2f, "weapon", "weapon_sks" ),
			new( 2f, "weapon", "weapon_ar15" ),
			new( 2f, "armor",  "vest4" ),
			new( 1f, "weapon", "weapon_vpo136" ),
			new( 1f, "weapon", "weapon_sr25" )
		] ),
		new( 2f, [
			new( 1f, "weapon", "weapon_fury13" )
		] )
	];

	// Exact GitHub MODE.LootSpawn parity: ONLY these modes spawn map loot!
	// DM, TDM, CStrike, GangWars, Riot, HL2DM, CrisisResponse, ScugArena, HomicideFear, Sandbox have ZERO ground loot!
	public static bool ModeHasMapLoot( ZGameModeId mode, ZHomicideSubMode sub )
	{
		if ( mode == ZGameModeId.Homicide && sub != ZHomicideSubMode.Fear ) return true;
		return mode is ZGameModeId.Defense or ZGameModeId.Superfighters or ZGameModeId.Pathowogen;
	}

	// Modes that spawn lootable physics containers (sv_lootspawn.lua loot_boxes + MODE.Lootables)
	// Superfighters explicitly sets MODE.noBoxes = true so it keeps loose ground pickups only.
	public static bool ModeHasLootProps( ZGameModeId mode, ZHomicideSubMode sub )
	{
		if ( ZConVars.LootPropsInAllModes ) return true;
		if ( mode == ZGameModeId.Homicide && sub != ZHomicideSubMode.Fear ) return true;
		return mode is ZGameModeId.Defense or ZGameModeId.Pathowogen or ZGameModeId.Coop;
	}

	// Exact GitHub hg.loot_amount (sv_lootspawn.lua:435-446)
	public static (int Min, int Max) GetLootAmountRange( int propSize ) => propSize switch
	{
		1 or 2 => (0, 1),
		3 or 4 or 5 => (1, 1),
		6 or 7 => (1, 2),
		8 => (2, 3),
		9 => (2, 4),
		>= 10 => (2, 5),
		_ => (0, 1)
	};

	private static LootEntry PickWeightedEntry( LootEntry[] entries )
	{
		float total = 0f;
		for ( int i = 0; i < entries.Length; i++ ) total += entries[i].Weight;
		float roll = Game.Random.Float( 0f, MathF.Max( 0.0001f, total ) );
		float acc = 0f;
		for ( int i = 0; i < entries.Length; i++ )
		{
			acc += entries[i].Weight;
			if ( roll <= acc ) return entries[i];
		}
		return entries[^1];
	}

	private static (string Kind, string Id, int Amount) RollTiers( LootTier[] tiers, float mul = 1f, ZPlayer opener = null )
	{
		int n = tiers.Length;
		float clampedMul = Math.Clamp( mul, 0.25f, 1.75f );
		float total = 0f;
		for ( int i = 0; i < n; i++ )
		{
			float factor = n <= 1 ? 1f : MathF.Pow( clampedMul, (float)i / (n - 1) * 1.4f );
			total += tiers[i].Weight * factor;
		}
		float roll = Game.Random.Float( 0f, MathF.Max( 0.0001f, total ) );
		float acc = 0f;
		LootTier chosen = tiers[^1];
		for ( int i = 0; i < n; i++ )
		{
			float factor = n <= 1 ? 1f : MathF.Pow( clampedMul, (float)i / (n - 1) * 1.4f );
			acc += tiers[i].Weight * factor;
			if ( roll <= acc ) { chosen = tiers[i]; break; }
		}
		var entry = PickWeightedEntry( chosen.Entries );
		return ResolveEntry( entry, opener );
	}

	private static (string Kind, string Id, int Amount) ResolveEntry( LootEntry entry, ZPlayer opener = null )
	{
		if ( entry.Kind == "ammo" && entry.Id == "*ammo*" )
		{
			// Exact sv_lootspawn.lua:279-297: 1/3 chance match caliber of a carried firearm
			if ( opener.IsValid() && opener.Inventory.IsValid() && Game.Random.Int( 1, 3 ) == 1 )
			{
				var carried = opener.Inventory.Items;
				var matchedCalibers = new List<(string Ammo, int MaxBox)>();
				for ( int i = 0; i < carried.Count; i++ )
				{
					var it = carried[i];
					if ( it is null ) continue;
					var d = ZWeaponDatabase.Get( it.WeaponId );
					if ( d is { IsFirearm: true } && !string.IsNullOrEmpty( d.AmmoType )
						&& !string.Equals( d.AmmoType, "none", StringComparison.OrdinalIgnoreCase ) )
					{
						var ad = ZAmmoDatabase.Get( d.AmmoType );
						int maxBox = (d.Category == ZWeaponCategory.Shotgun || (ad?.IsBuckshot ?? false)) ? 8
							: (d.Category is ZWeaponCategory.Sniper or ZWeaponCategory.Revolver || d.BoltAction) ? 8
							: Math.Clamp( d.ClipSize, 10, 30 );
						matchedCalibers.Add( (d.AmmoType, maxBox) );
					}
				}
				if ( matchedCalibers.Count > 0 )
				{
					var pick = Game.Random.FromArray( matchedCalibers.ToArray() );
					return ("ammo", pick.Ammo, Game.Random.Int( Math.Max( 2, pick.MaxBox / 2 ), pick.MaxBox ));
				}
			}
			var a = Game.Random.FromArray( GitHubAmmoPool );
			return ("ammo", a.Ammo, Game.Random.Int( Math.Max( 2, a.Amount / 2 ), Math.Max( 2, a.Amount ) ));
		}
		return (entry.Kind, entry.Id, entry.Amount);
	}

	public static (string Kind, string Id, int Amount) RollCoopLoot( bool rebelTier )
	{
		var entry = PickWeightedEntry( rebelTier ? CoopRebelEntries : CoopCivEntries );
		return ResolveEntry( entry );
	}

	/// <summary>
	/// Exact GitHub sv_lootspawn.lua ZB_InventoryChecked / hg.GenerateLoot roll for containers.
	/// </summary>
	public static List<ZLootItem> RollContainerItems(
		ZPlayer opener,
		ZGameModeId mode,
		ZHomicideSubMode sub,
		int propSize,
		string propCategory,
		float roundElapsedSeconds )
	{
		var result = new List<ZLootItem>();
		if ( !ModeHasLootProps( mode, sub ) ) return result;

		// Exact sv_lootspawn.lua:191-214 karma / traitor / LootOnTime multiplier
		float mul = 1f;
		if ( opener.IsValid() )
		{
			bool traitorOpened = opener.Role == ZRole.Traitor;
			float karma = opener.PlayerData.IsValid() ? opener.PlayerData.Karma : 100f;
			mul = traitorOpened ? 1.5f
				: karma < 30f ? 0.25f
				: karma < 70f ? 0.5f
				: karma >= 100f ? 1.25f
				: 1f;
		}
		if ( mode == ZGameModeId.Homicide || mode == ZGameModeId.Pathowogen )
		{
			float div = mode == ZGameModeId.Homicide ? 500f : 300f;
			float hi = Math.Clamp( mul * (MathF.Max( 0f, roundElapsedSeconds ) / div), 0.25f, 1.75f );
			mul = Game.Random.Float( MathF.Min( 1f, hi ), MathF.Max( 1f, hi ) );
		}

		var (minAmt, maxAmt) = GetLootAmountRange( propSize );
		int amount = Game.Random.Int( minAmt, maxAmt );
		if ( amount <= 0 ) return result;

		var seenWeapons = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var seenArmorSlots = new HashSet<ZArmorSlot>();
		var ammoStacks = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );

		for ( int i = 0; i < amount; i++ )
		{
			string kind, id;
			int amt;
			if ( mode == ZGameModeId.Pathowogen && roundElapsedSeconds < 90f )
			{
				(kind, id, amt) = ResolveEntry( PickWeightedEntry( PathowogenTiers[0].Entries ), opener );
			}
			else if ( mode == ZGameModeId.Homicide )
			{
				var tiers = sub == ZHomicideSubMode.StateOfEmergency ? HomicideSoeTiers : HomicideStandardTiers;
				(kind, id, amt) = RollTiers( tiers, mul, opener );
			}
			else if ( mode == ZGameModeId.Defense )
			{
				(kind, id, amt) = RollTiers( DefenseTiers, mul, opener );
			}
			else if ( mode == ZGameModeId.Pathowogen )
			{
				(kind, id, amt) = RollTiers( PathowogenTiers, mul, opener );
			}
			else if ( mode == ZGameModeId.Coop )
			{
				bool rebel = Game.Random.Float() < 0.35f;
				(kind, id, amt) = ResolveEntry( PickWeightedEntry( rebel ? CoopRebelEntries : CoopCivEntries ), opener );
			}
			else
			{
				// Admin override hg_lootprops_allmodes fallback matching sv_lootspawn.lua:236
				(kind, id, amt) = RollTiers( HomicideSoeTiers, mul, opener );
			}

			if ( string.IsNullOrEmpty( kind ) || string.IsNullOrEmpty( id ) ) continue;

			if ( kind == "weapon" )
			{
				if ( !seenWeapons.Add( id ) ) continue;
				var def = ZWeaponDatabase.Get( id );
				var wi = ZWeaponItem.Create( id, loaded: true );
				if ( def is null || wi is null ) continue;
				result.Add( new ZLootItem
				{
					Kind = "weapon",
					Id = id,
					DisplayName = def.Name,
					Clip = wi.Clip,
					Chambered = wi.Chambered,
					MedPool = wi.MedPool,
					BloodBagType = wi.BloodBagType,
					Amount = Math.Max( 1, wi.StackCount ),
					ItemJson = Json.Serialize( wi )
				} );
			}
			else if ( kind == "armor" )
			{
				var ad = ZArmorDatabase.Get( id );
				if ( ad is null || !seenArmorSlots.Add( ad.Slot ) ) continue;
				result.Add( new ZLootItem
				{
					Kind = "armor",
					Id = id,
					DisplayName = ad.Name,
					Amount = 1,
					Durability = ad.DurabilityMax
				} );
			}
			else if ( kind == "ammo" )
			{
				int count = Math.Max( 1, amt );
				ammoStacks.TryGetValue( id, out int cur );
				ammoStacks[id] = cur + count;
			}
		}

		foreach ( var kv in ammoStacks )
		{
			result.Add( new ZLootItem
			{
				Kind = "ammo",
				Id = kv.Key,
				DisplayName = $"{kv.Key} x{kv.Value}",
				Amount = kv.Value
			} );
		}

		// Exact GitHub tab order: Weapons -> Ammo -> Armor
		result.Sort( static ( a, b ) =>
		{
			static int Rank( string k ) => k switch { "weapon" => 0, "ammo" => 1, "armor" => 2, _ => 3 };
			int r = Rank( a.Kind ).CompareTo( Rank( b.Kind ) );
			return r != 0 ? r : string.Compare( a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase );
		} );
		return result;
	}

	public static (string Kind, string Id, int Amount) RollLoot( ZSpawnKind kind, ZGameModeId mode, ZHomicideSubMode sub )
	{
		// Strictly follow each mode's exact GitHub LootTable — NEVER roll non-GitHub weapons/items!
		if ( mode == ZGameModeId.Homicide )
		{
			var tiers = sub == ZHomicideSubMode.StateOfEmergency ? HomicideSoeTiers : HomicideStandardTiers;
			if ( kind is ZSpawnKind.LootMed or ZSpawnKind.LootFood )
			{
				// Prefer Tier 1 (meds/consumables) strictly from this mode's own GitHub table
				return ResolveEntry( PickWeightedEntry( tiers[0].Entries ) );
			}
			return RollTiers( tiers );
		}
		if ( mode == ZGameModeId.Defense )
			return RollTiers( DefenseTiers );
		if ( mode == ZGameModeId.Superfighters )
			return RollTiers( SfdTiers );
		if ( mode == ZGameModeId.Pathowogen )
		{
			if ( kind is ZSpawnKind.LootMed or ZSpawnKind.LootFood )
				return ResolveEntry( PickWeightedEntry( PathowogenTiers[0].Entries ) );
			return RollTiers( PathowogenTiers );
		}
		if ( mode == ZGameModeId.Coop )
			return RollCoopLoot( rebelTier: true );

		return ("", "", 0);
	}
}

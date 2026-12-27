namespace ZCity;

public sealed class ZShopEntry
{
	public string Id { get; init; }
	public string Kind { get; init; } // "weapon", "armor", "ammo", "gear"
	public string Name { get; init; }
	public string Group { get; init; }
	public string BuyCategory { get; init; }
	public int Price { get; init; }
	public bool TraitorOnly { get; init; }
	public ZTeam? TeamFilter { get; init; }
	public int Amount { get; init; } = 1;
	public string[] Attachments { get; init; } = [];
}

public static class ZShopDatabase
{
	public const int MaxBuyAttachmentsPerWeapon = 8;

	// Exact sh_tdm.lua category priority order for the TDM / Counter-Strike Buy Menu
	public static readonly string[] TdmBuyCategories =
	[
		"Pistols",
		"Carbines",
		"Assault",
		"Submachine",
		"Special",
		"Shotguns",
		"Heavy",
		"Marksman/Sniper",
		"Equipment",
		"Melee",
		"Medical",
		"Explosive",
		"Ammo"
	];

	[SkipHotload] private static List<ZShopEntry> _entries;
	[SkipHotload] private static Dictionary<string, string[]> _resolvedAttCache;
	public static List<ZShopEntry> Entries => _entries ??= BuildEntries();

	public static ZShopEntry FindAmmoEntryForWeapon( string weaponId )
	{
		var def = ZWeaponDatabase.Get( weaponId );
		if ( def is not { IsFirearm: true } || string.IsNullOrWhiteSpace( def.AmmoType ) ) return null;
		foreach ( var e in Entries )
		{
			if ( e.Kind == "ammo" && !e.TraitorOnly && string.Equals( e.Id, def.AmmoType, StringComparison.OrdinalIgnoreCase ) )
				return e;
		}
		return null;
	}

	/// <summary>
	/// Tiered attachment price used identically by both client Buy Menu UI and authoritative server buy handler:
	/// Magnified optics &amp; suppressors = $150, Holo/Reflex sights = $100, Grips/Lasers/Other = $50.
	/// </summary>
	public static int GetAttachmentPrice( string attId )
	{
		if ( string.IsNullOrWhiteSpace( attId ) ) return ZGameManager.ShopAttachmentPrice;
		ZAttachmentExactData.TryGet( attId, out var aEx );
		var catDef = ZGModCatalog.GetAttachment( attId );
		string slot = (aEx?.Slot ?? catDef?.Slot ?? "").ToLowerInvariant();
		bool isMagnified = aEx?.IsOptic == true
			|| catDef?.IsScope == true
			|| attId.StartsWith( "optic", StringComparison.OrdinalIgnoreCase );
		bool isIron = attId.StartsWith( "ironsight", StringComparison.OrdinalIgnoreCase );

		if ( isMagnified ) return 150;
		if ( slot == "barrel"
			|| attId.StartsWith( "supressor", StringComparison.OrdinalIgnoreCase )
			|| attId.StartsWith( "suppressor", StringComparison.OrdinalIgnoreCase ) )
			return 150;
		if ( slot == "sight" && !isIron ) return 100;
		return ZGameManager.ShopAttachmentPrice; // $50 for grips, lasers, irons, misc
	}

	/// <summary>
	/// Resolves 4-8 best genuinely compatible EFT attachments for any shop firearm,
	/// preserving curated sh_tdm.lua picks first and topping up balanced slots via ZInventory.IsAttachmentCompatible.
	/// </summary>
	public static string[] GetAttachmentsForWeapon( ZShopEntry entry )
	{
		if ( entry is null || entry.Kind != "weapon" || string.IsNullOrEmpty( entry.Id ) )
			return [];
		var def = ZWeaponDatabase.Get( entry.Id );
		if ( def is not { IsFirearm: true } ) return [];

		_resolvedAttCache ??= new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		if ( _resolvedAttCache.TryGetValue( entry.Id, out var cached ) )
			return cached;

		var picked = new List<string>( MaxBuyAttachmentsPerWeapon );
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		void TryAdd( string aid )
		{
			if ( picked.Count >= MaxBuyAttachmentsPerWeapon || string.IsNullOrEmpty( aid ) || seen.Contains( aid ) ) return;
			if ( ZGModCatalog.GetAttachment( aid ) is null ) return;
			if ( !ZInventory.IsAttachmentCompatible( entry.Id, aid, out _ ) ) return;
			seen.Add( aid );
			picked.Add( aid );
		}

		// 1. Preserve curated sh_tdm.lua attachments first
		if ( entry.Attachments is { Length: > 0 } )
		{
			foreach ( var aid in entry.Attachments )
				TryAdd( aid );
		}

		// 2. Collect all remaining compatible non-iron attachments grouped by tactical role
		var holos = new List<string>();
		var optics = new List<string>();
		var barrels = new List<string>();
		var grips = new List<string>();
		var lasers = new List<string>();
		var extras = new List<string>();

		foreach ( var att in ZGModCatalog.Attachments.Values.OrderBy( a => a.Id, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( att is null || string.IsNullOrEmpty( att.Id ) || seen.Contains( att.Id ) ) continue;
			if ( att.Id.StartsWith( "ironsight", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !ZInventory.IsAttachmentCompatible( entry.Id, att.Id, out string slot ) ) continue;

			string sl = (slot ?? att.Slot ?? "").ToLowerInvariant();
			bool isScope = att.IsScope
				|| (ZAttachmentExactData.TryGet( att.Id, out var aEx ) && aEx.IsOptic)
				|| att.Id.StartsWith( "optic", StringComparison.OrdinalIgnoreCase );
			if ( sl == "sight" && !isScope ) holos.Add( att.Id );
			else if ( sl == "sight" && isScope ) optics.Add( att.Id );
			else if ( sl == "barrel" ) barrels.Add( att.Id );
			else if ( sl == "grip" ) grips.Add( att.Id );
			else if ( sl == "underbarrel" ) lasers.Add( att.Id );
			else extras.Add( att.Id );
		}

		void AddUpTo( List<string> pool, int maxTake )
		{
			int taken = 0;
			foreach ( var id in pool )
			{
				if ( taken >= maxTake || picked.Count >= MaxBuyAttachmentsPerWeapon ) break;
				int before = picked.Count;
				TryAdd( id );
				if ( picked.Count > before ) taken++;
			}
		}

		// Balanced slot mix (holo + suppressor + scope + grip + laser), then top up to 8
		AddUpTo( holos, 2 );
		AddUpTo( barrels, 2 );
		AddUpTo( optics, 2 );
		AddUpTo( grips, 1 );
		AddUpTo( lasers, 1 );
		AddUpTo( holos, MaxBuyAttachmentsPerWeapon );
		AddUpTo( optics, MaxBuyAttachmentsPerWeapon );
		AddUpTo( barrels, MaxBuyAttachmentsPerWeapon );
		AddUpTo( grips, MaxBuyAttachmentsPerWeapon );
		AddUpTo( lasers, MaxBuyAttachmentsPerWeapon );
		AddUpTo( extras, MaxBuyAttachmentsPerWeapon );

		var result = picked.ToArray();
		_resolvedAttCache[entry.Id] = result;
		return result;
	}

	private static List<ZShopEntry> BuildEntries() => new()
	{
		// ==================== PISTOLS & REVOLVERS ====================
		new() { Id = "weapon_hk_usp", Kind = "weapon", Name = "HK-USP", Group = "Pistols", BuyCategory = "Pistols", Price = 500, Attachments = [ "supressor3", "supressor4" ] },
		new() { Id = "weapon_glock17", Kind = "weapon", Name = "Glock-17", Group = "Pistols", BuyCategory = "Pistols", Price = 550, Attachments = [ "supressor4", "holo16", "laser3", "laser1" ] },
		new() { Id = "weapon_glock26", Kind = "weapon", Name = "Glock-26", Group = "Pistols", BuyCategory = "Pistols", Price = 450 },
		new() { Id = "weapon_glock18c", Kind = "weapon", Name = "Glock-18C", Group = "Pistols", BuyCategory = "Pistols", Price = 1400, Attachments = [ "supressor4", "holo16", "laser3", "laser1" ] },
		new() { Id = "weapon_p22", Kind = "weapon", Name = "Walther P22", Group = "Pistols", BuyCategory = "Pistols", Price = 300, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_makarov", Kind = "weapon", Name = "Makarov PM", Group = "Pistols", BuyCategory = "Pistols", Price = 300 },
		new() { Id = "weapon_tokarev", Kind = "weapon", Name = "TT-33", Group = "Pistols", BuyCategory = "Pistols", Price = 350, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_deagle", Kind = "weapon", Name = "Desert Eagle", Group = "Pistols", BuyCategory = "Pistols", Price = 900 },
		new() { Id = "weapon_revolver2", Kind = "weapon", Name = "MR-96", Group = "Pistols", BuyCategory = "Pistols", Price = 750, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_fn45", Kind = "weapon", Name = "FNX-45", Group = "Pistols", BuyCategory = "Pistols", Price = 700, Attachments = [ "supressor4", "holo16", "laser3", "laser1" ] },
		new() { Id = "weapon_m45", Kind = "weapon", Name = "Colt M45A1", Group = "Pistols", BuyCategory = "Pistols", Price = 450 },
		new() { Id = "weapon_m1911", Kind = "weapon", Name = "Colt M1911", Group = "Pistols", BuyCategory = "Pistols", Price = 400 },
		new() { Id = "weapon_browninghp", Kind = "weapon", Name = "Browning Hi-Power", Group = "Pistols", BuyCategory = "Pistols", Price = 700 },
		new() { Id = "weapon_px4beretta", Kind = "weapon", Name = "Beretta PX4", Group = "Pistols", BuyCategory = "Pistols", Price = 400, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_pl15", Kind = "weapon", Name = "PL-15", Group = "Pistols", BuyCategory = "Pistols", Price = 500, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_cz75", Kind = "weapon", Name = "CZ 75", Group = "Pistols", BuyCategory = "Pistols", Price = 500, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_cz75a", Kind = "weapon", Name = "CZ 75-A", Group = "Pistols", BuyCategory = "Pistols", Price = 1350, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_m9beretta", Kind = "weapon", Name = "Beretta M9", Group = "Pistols", BuyCategory = "Pistols", Price = 550 },
		new() { Id = "weapon_revolver357", Kind = "weapon", Name = "Colt King Cobra .357", Group = "Pistols", BuyCategory = "Pistols", Price = 800 },
		new() { Id = "weapon_draco", Kind = "weapon", Name = "Micro Draco", Group = "Pistols", BuyCategory = "Pistols", Price = 1300, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_dracovska", Kind = "weapon", Name = "VSKA Draco", Group = "Pistols", BuyCategory = "Pistols", Price = 1450, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_ar_pistol", Kind = "weapon", Name = "AR-15 Pistol", Group = "Pistols", BuyCategory = "Pistols", Price = 1500, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_taser", Kind = "weapon", Name = "Taser X26", Group = "Pistols", BuyCategory = "Pistols", Price = 400, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_osapb", Kind = "weapon", Name = "PB-4 Osa", Group = "Pistols", BuyCategory = "Pistols", Price = 350 },
		new() { Id = "weapon_mp-80", Kind = "weapon", Name = "MP-80-13T", Group = "Pistols", BuyCategory = "Pistols", Price = 250 },
		new() { Id = "weapon_zoraki", Kind = "weapon", Name = "Zoraki Stalker M906", Group = "Pistols", BuyCategory = "Pistols", Price = 150 },
		new() { Id = "weapon_flintlock", Kind = "weapon", Name = "Heavy Dragoon Pistol", Group = "Pistols", BuyCategory = "Pistols", Price = 350 },

		// ==================== CARBINES ====================
		new() { Id = "weapon_winchester", Kind = "weapon", Name = "Winchester 1894", Group = "Rifles", BuyCategory = "Carbines", Price = 1600 },
		new() { Id = "weapon_sok94", Kind = "weapon", Name = "Vepr SOK-94-03", Group = "Rifles", BuyCategory = "Carbines", Price = 1750, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_vpo209", Kind = "weapon", Name = "VPO-209", Group = "Rifles", BuyCategory = "Carbines", Price = 1900, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_vpo136", Kind = "weapon", Name = "VPO-136", Group = "Rifles", BuyCategory = "Carbines", Price = 2000, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_ar15", Kind = "weapon", Name = "AR-15", Group = "Rifles", BuyCategory = "Carbines", Price = 2100, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_mini14", Kind = "weapon", Name = "Mini-14", Group = "Rifles", BuyCategory = "Carbines", Price = 2200 },

		// ==================== ASSAULT RIFLES ====================
		new() { Id = "weapon_ak74u", Kind = "weapon", Name = "AKS-74U", Group = "Rifles", BuyCategory = "Assault", Price = 2100, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_akmwreked", Kind = "weapon", Name = "Underground AKM", Group = "Rifles", BuyCategory = "Assault", Price = 2200, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_ak74", Kind = "weapon", Name = "AK-74", Group = "Rifles", BuyCategory = "Assault", Price = 2400, TeamFilter = ZTeam.Terrorist, Attachments = [ "holo6", "holo1", "holo2", "supressor1", "supressor8", "optic7" ] },
		new() { Id = "weapon_ak200", Kind = "weapon", Name = "AK-200", Group = "Rifles", BuyCategory = "Assault", Price = 2900, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_akm", Kind = "weapon", Name = "AKM", Group = "Rifles", BuyCategory = "Assault", Price = 3200, TeamFilter = ZTeam.Terrorist, Attachments = [ "holo6", "holo1", "holo2", "supressor1", "optic7" ] },
		new() { Id = "weapon_ak203", Kind = "weapon", Name = "AK-203", Group = "Rifles", BuyCategory = "Assault", Price = 3450, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_asval", Kind = "weapon", Name = "AS Val", Group = "Rifles", BuyCategory = "Assault", Price = 3800, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_ash12", Kind = "weapon", Name = "ASH-12", Group = "Rifles", BuyCategory = "Assault", Price = 4900, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_m16a2", Kind = "weapon", Name = "M16A2", Group = "Rifles", BuyCategory = "Assault", Price = 2400, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_ac556", Kind = "weapon", Name = "Ruger AC-556", Group = "Rifles", BuyCategory = "Assault", Price = 2550, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_m4a1", Kind = "weapon", Name = "M4A1", Group = "Rifles", BuyCategory = "Assault", Price = 2700, TeamFilter = ZTeam.Police, Attachments = [ "holo1", "holo2", "supressor2", "holo15", "optic8" ] },
		new() { Id = "weapon_hk416", Kind = "weapon", Name = "HK416", Group = "Rifles", BuyCategory = "Assault", Price = 3000, TeamFilter = ZTeam.Police, Attachments = [ "holo1", "holo2", "supressor2", "holo15", "optic8" ] },
		new() { Id = "weapon_sg552", Kind = "weapon", Name = "SG 552 Commando", Group = "Rifles", BuyCategory = "Assault", Price = 3350, TeamFilter = ZTeam.Police },

		// ==================== SUBMACHINE GUNS ====================
		new() { Id = "weapon_mp5", Kind = "weapon", Name = "MP-5", Group = "SMGs", BuyCategory = "Submachine", Price = 1500, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_mp7", Kind = "weapon", Name = "MP-7", Group = "SMGs", BuyCategory = "Submachine", Price = 2300, Attachments = [ "holo1", "holo2", "supressor2", "holo15" ] },
		new() { Id = "weapon_ab10", Kind = "weapon", Name = "AB-10", Group = "SMGs", BuyCategory = "Submachine", Price = 1150, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_skorpion", Kind = "weapon", Name = "Skorpion vz. 61", Group = "SMGs", BuyCategory = "Submachine", Price = 1200, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_tec9", Kind = "weapon", Name = "TEC-9", Group = "SMGs", BuyCategory = "Submachine", Price = 1250, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_uzi", Kind = "weapon", Name = "Uzi", Group = "SMGs", BuyCategory = "Submachine", Price = 1300, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_pm9", Kind = "weapon", Name = "PM-9", Group = "SMGs", BuyCategory = "Submachine", Price = 1450, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_mac11", Kind = "weapon", Name = "MAC-11", Group = "SMGs", BuyCategory = "Submachine", Price = 1600, TeamFilter = ZTeam.Terrorist, Attachments = [ "supressor4" ] },
		new() { Id = "weapon_colt9mm", Kind = "weapon", Name = "Colt 9mm SMG", Group = "SMGs", BuyCategory = "Submachine", Price = 1750, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_tmp", Kind = "weapon", Name = "Steyr TMP", Group = "SMGs", BuyCategory = "Submachine", Price = 2100, TeamFilter = ZTeam.Police, Attachments = [ "holo1", "holo2", "supressor4", "holo15" ] },
		new() { Id = "weapon_vector", Kind = "weapon", Name = "KRISS Vector", Group = "SMGs", BuyCategory = "Submachine", Price = 2300, TeamFilter = ZTeam.Police, Attachments = [ "holo1", "holo2", "supressor4", "holo15" ] },
		new() { Id = "weapon_p90", Kind = "weapon", Name = "P90", Group = "SMGs", BuyCategory = "Submachine", Price = 2300, TeamFilter = ZTeam.Police, Attachments = [ "holo1", "holo2", "supressor4", "holo15" ] },

		// ==================== SPECIAL ====================
		new() { Id = "weapon_hg_bow", Kind = "weapon", Name = "\"Deer Hunter\" Bow", Group = "Rifles", BuyCategory = "Special", Price = 2000 },
		new() { Id = "weapon_hg_crossbow", Kind = "weapon", Name = "Homemade Crossbow", Group = "Rifles", BuyCategory = "Special", Price = 1850, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_musket", Kind = "weapon", Name = "Long Land Pattern", Group = "Rifles", BuyCategory = "Special", Price = 1200 },

		// ==================== SHOTGUNS ====================
		new() { Id = "weapon_doublebarrel_short", Kind = "weapon", Name = "Sawed-off IZh-43", Group = "Shotguns", BuyCategory = "Shotguns", Price = 800, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_toz106", Kind = "weapon", Name = "TOZ-106", Group = "Shotguns", BuyCategory = "Shotguns", Price = 950, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_doublebarrel", Kind = "weapon", Name = "IZh-43", Group = "Shotguns", BuyCategory = "Shotguns", Price = 1100, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_remington870", Kind = "weapon", Name = "Remington-870", Group = "Shotguns", BuyCategory = "Shotguns", Price = 1700, Attachments = [ "holo1", "holo2", "supressor5", "holo15" ] },
		new() { Id = "weapon_m590a1", Kind = "weapon", Name = "Mossberg 590A1", Group = "Shotguns", BuyCategory = "Shotguns", Price = 1850, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_spas12", Kind = "weapon", Name = "SPAS-12", Group = "Shotguns", BuyCategory = "Shotguns", Price = 2200, Attachments = [ "supressor5" ] },
		new() { Id = "weapon_xm1014", Kind = "weapon", Name = "XM-1014", Group = "Shotguns", BuyCategory = "Shotguns", Price = 2300, Attachments = [ "holo14", "holo3" ] },
		new() { Id = "weapon_saiga12", Kind = "weapon", Name = "Saiga-12", Group = "Shotguns", BuyCategory = "Shotguns", Price = 2450, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_m4super", Kind = "weapon", Name = "Benelli M4 Super 90", Group = "Shotguns", BuyCategory = "Shotguns", Price = 2500, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_ks23", Kind = "weapon", Name = "KS-23", Group = "Shotguns", BuyCategory = "Shotguns", Price = 2900, TeamFilter = ZTeam.Terrorist },

		// ==================== HEAVY / LMG ====================
		new() { Id = "weapon_rpk", Kind = "weapon", Name = "RPK-74", Group = "Snipers", BuyCategory = "Heavy", Price = 3700, TeamFilter = ZTeam.Terrorist, Attachments = [ "optic4", "holo6", "holo13", "holo14" ] },
		new() { Id = "weapon_pkm", Kind = "weapon", Name = "PKM", Group = "Snipers", BuyCategory = "Heavy", Price = 7800, TeamFilter = ZTeam.Terrorist, Attachments = [ "optic4" ] },
		new() { Id = "weapon_m249", Kind = "weapon", Name = "M249", Group = "Snipers", BuyCategory = "Heavy", Price = 5750, TeamFilter = ZTeam.Police, Attachments = [ "holo1", "holo2", "supressor2", "holo15" ] },
		new() { Id = "weapon_hk21", Kind = "weapon", Name = "HK21", Group = "Snipers", BuyCategory = "Heavy", Price = 6400, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_m60", Kind = "weapon", Name = "M60", Group = "Snipers", BuyCategory = "Heavy", Price = 7000, TeamFilter = ZTeam.Police },

		// ==================== MARKSMAN / SNIPER ====================
		new() { Id = "weapon_mosin", Kind = "weapon", Name = "Mosin-Nagant M38", Group = "Snipers", BuyCategory = "Marksman/Sniper", Price = 1900, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_kar98", Kind = "weapon", Name = "Karabiner 98k", Group = "Snipers", BuyCategory = "Marksman/Sniper", Price = 2100, Attachments = [ "optic12" ] },
		new() { Id = "weapon_sks", Kind = "weapon", Name = "SKS", Group = "Rifles", BuyCategory = "Marksman/Sniper", Price = 2900, TeamFilter = ZTeam.Terrorist, Attachments = [ "optic4" ] },
		new() { Id = "weapon_m98b", Kind = "weapon", Name = "Barrett M98B", Group = "Snipers", BuyCategory = "Marksman/Sniper", Price = 4200 },
		new() { Id = "weapon_svd", Kind = "weapon", Name = "SVD", Group = "Snipers", BuyCategory = "Marksman/Sniper", Price = 5200, TeamFilter = ZTeam.Terrorist, Attachments = [ "optic4" ] },
		new() { Id = "weapon_sr25", Kind = "weapon", Name = "SR-25", Group = "Snipers", BuyCategory = "Marksman/Sniper", Price = 5500, TeamFilter = ZTeam.Police, Attachments = [ "supressor7", "optic6", "optic2", "grip2" ] },

		// ==================== EQUIPMENT, ARMOR & TACTICAL TOOLS ====================
		new() { Id = "vest8", Kind = "armor", Name = "PACA Soft Armor", Group = "Armor", BuyCategory = "Equipment", Price = 300 },
		new() { Id = "vest3", Kind = "armor", Name = "IIIA Vest", Group = "Armor", BuyCategory = "Equipment", Price = 450 },
		new() { Id = "vest4", Kind = "armor", Name = "III Vest", Group = "Armor", BuyCategory = "Equipment", Price = 650 },
		new() { Id = "vest5", Kind = "armor", Name = "MF-UNTAR Body Armor", Group = "Armor", BuyCategory = "Equipment", Price = 750 },
		new() { Id = "vest2", Kind = "armor", Name = "Police Riot Vest", Group = "Armor", BuyCategory = "Equipment", Price = 850, TeamFilter = ZTeam.Police },
		new() { Id = "vest6", Kind = "armor", Name = "SWAT Ballistic Vest", Group = "Armor", BuyCategory = "Equipment", Price = 950, TeamFilter = ZTeam.Police },
		new() { Id = "vest7", Kind = "armor", Name = "6B13 Flora", Group = "Armor", BuyCategory = "Equipment", Price = 950, TeamFilter = ZTeam.Terrorist },
		new() { Id = "vest1", Kind = "armor", Name = "IV Vest", Group = "Armor", BuyCategory = "Equipment", Price = 1000 },
		new() { Id = "helmet7", Kind = "armor", Name = "Pot Helmet", Group = "Armor", BuyCategory = "Equipment", Price = 100, TeamFilter = ZTeam.Terrorist },
		new() { Id = "helmet2", Kind = "armor", Name = "Motorcycle Helmet", Group = "Armor", BuyCategory = "Equipment", Price = 200 },
		new() { Id = "helmet6", Kind = "armor", Name = "SSh-68 Steel Helmet", Group = "Armor", BuyCategory = "Equipment", Price = 300, TeamFilter = ZTeam.Terrorist },
		new() { Id = "helmet1", Kind = "armor", Name = "ACH III Helmet", Group = "Armor", BuyCategory = "Equipment", Price = 350 },
		new() { Id = "helmet3", Kind = "armor", Name = "Riot Helmet", Group = "Armor", BuyCategory = "Equipment", Price = 450, TeamFilter = ZTeam.Police },
		new() { Id = "helmet4", Kind = "armor", Name = "HighCom Striker ACHHC", Group = "Armor", BuyCategory = "Equipment", Price = 550 },
		new() { Id = "helmet5", Kind = "armor", Name = "SWAT Ballistic Helmet", Group = "Armor", BuyCategory = "Equipment", Price = 650, TeamFilter = ZTeam.Police },
		new() { Id = "balaclava", Kind = "armor", Name = "Balaclava", Group = "Armor", BuyCategory = "Equipment", Price = 50 },
		new() { Id = "gasmask1", Kind = "armor", Name = "M40 Gas Mask", Group = "Armor", BuyCategory = "Equipment", Price = 250 },
		new() { Id = "mask2", Kind = "armor", Name = "Steel Welding Mask", Group = "Armor", BuyCategory = "Equipment", Price = 400, TeamFilter = ZTeam.Terrorist },
		new() { Id = "mask1", Kind = "armor", Name = "Ballistic Mask", Group = "Armor", BuyCategory = "Equipment", Price = 650 },
		new() { Id = "headphones1", Kind = "armor", Name = "MSA Sordin Headset", Group = "Armor", BuyCategory = "Equipment", Price = 300 },
		new() { Id = "nvg1", Kind = "armor", Name = "NVG-GPNVG-18", Group = "Armor", BuyCategory = "Equipment", Price = 450 },
		new() { Id = "backpack1", Kind = "armor", Name = "Tactical Backpack", Group = "Armor", BuyCategory = "Equipment", Price = 350 },
		new() { Id = "hg_flashlight", Kind = "gear", Name = "Flashlight", Group = "Armor", BuyCategory = "Equipment", Price = 250 },
		new() { Id = "weapon_ducttape", Kind = "weapon", Name = "Duct Tape", Group = "Gear", BuyCategory = "Equipment", Price = 150 },
		new() { Id = "weapon_hg_jam", Kind = "weapon", Name = "Door Wedge", Group = "Gear", BuyCategory = "Equipment", Price = 200 },
		new() { Id = "weapon_grapplinghook", Kind = "weapon", Name = "Grappling Hook", Group = "Gear", BuyCategory = "Equipment", Price = 600 },
		new() { Id = "weapon_handcuffs", Kind = "weapon", Name = "Handcuffs", Group = "Gear", BuyCategory = "Equipment", Price = 150, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_hg_motiontracker", Kind = "weapon", Name = "Motion Detector", Group = "Gear", BuyCategory = "Equipment", Price = 550, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_hg_extinguisher", Kind = "weapon", Name = "Fire Extinguisher", Group = "Gear", BuyCategory = "Equipment", Price = 200 },

		// ==================== MELEE ====================
		new() { Id = "weapon_melee", Kind = "weapon", Name = "Combat Knife", Group = "Gear", BuyCategory = "Melee", Price = 100 },
		new() { Id = "weapon_pocketknife", Kind = "weapon", Name = "Pocket Knife", Group = "Gear", BuyCategory = "Melee", Price = 75 },
		new() { Id = "weapon_sogknife", Kind = "weapon", Name = "SOG SEAL 2000", Group = "Gear", BuyCategory = "Melee", Price = 250 },
		new() { Id = "weapon_buck200knife", Kind = "weapon", Name = "Buck 120 General", Group = "Gear", BuyCategory = "Melee", Price = 250 },
		new() { Id = "weapon_hg_machete", Kind = "weapon", Name = "Machete", Group = "Gear", BuyCategory = "Melee", Price = 300, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hatchet", Kind = "weapon", Name = "Hatchet", Group = "Gear", BuyCategory = "Melee", Price = 300, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_tomahawk", Kind = "weapon", Name = "Tomahawk", Group = "Gear", BuyCategory = "Melee", Price = 300, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_hg_tonfa", Kind = "weapon", Name = "Police Tonfa", Group = "Gear", BuyCategory = "Melee", Price = 100, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_ram", Kind = "weapon", Name = "Battering Ram", Group = "Gear", BuyCategory = "Melee", Price = 100, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_hg_crowbar", Kind = "weapon", Name = "Crowbar", Group = "Gear", BuyCategory = "Melee", Price = 200 },
		new() { Id = "weapon_hg_axe", Kind = "weapon", Name = "Woodcutting Axe", Group = "Gear", BuyCategory = "Melee", Price = 350 },
		new() { Id = "weapon_hg_sledgehammer", Kind = "weapon", Name = "Sledgehammer", Group = "Gear", BuyCategory = "Melee", Price = 400 },
		new() { Id = "weapon_hg_shovel", Kind = "weapon", Name = "Shovel", Group = "Gear", BuyCategory = "Melee", Price = 200 },
		new() { Id = "weapon_bat", Kind = "weapon", Name = "Bat", Group = "Gear", BuyCategory = "Melee", Price = 150 },
		new() { Id = "weapon_hammer", Kind = "weapon", Name = "Hammer", Group = "Gear", BuyCategory = "Melee", Price = 125 },
		new() { Id = "weapon_leadpipe", Kind = "weapon", Name = "Lead Pipe", Group = "Gear", BuyCategory = "Melee", Price = 125 },
		new() { Id = "weapon_hg_spear", Kind = "weapon", Name = "Spear", Group = "Gear", BuyCategory = "Melee", Price = 200, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_spear_knife", Kind = "weapon", Name = "Modified Spear", Group = "Gear", BuyCategory = "Melee", Price = 275, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_spear_pro", Kind = "weapon", Name = "Pro Spear", Group = "Gear", BuyCategory = "Melee", Price = 350, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_shuriken", Kind = "weapon", Name = "Shuriken", Group = "Gear", BuyCategory = "Melee", Price = 150 },
		new() { Id = "weapon_pan", Kind = "weapon", Name = "Pan", Group = "Gear", BuyCategory = "Melee", Price = 100 },
		new() { Id = "weapon_brick", Kind = "weapon", Name = "Brick", Group = "Gear", BuyCategory = "Melee", Price = 50 },
		new() { Id = "weapon_hg_bottle", Kind = "weapon", Name = "Bottle", Group = "Gear", BuyCategory = "Melee", Price = 50 },
		new() { Id = "weapon_hg_bottlebroken", Kind = "weapon", Name = "Broken Bottle", Group = "Gear", BuyCategory = "Melee", Price = 75 },
		new() { Id = "weapon_hg_glassshard_taped", Kind = "weapon", Name = "Taped Glass Shard", Group = "Gear", BuyCategory = "Melee", Price = 75 },
		new() { Id = "weapon_gymnasticstick", Kind = "weapon", Name = "Gymnastic Stick", Group = "Gear", BuyCategory = "Melee", Price = 75 },
		new() { Id = "weapon_chair_leg", Kind = "weapon", Name = "Chair Leg", Group = "Gear", BuyCategory = "Melee", Price = 50 },
		new() { Id = "weapon_table_leg", Kind = "weapon", Name = "Table Leg", Group = "Gear", BuyCategory = "Melee", Price = 50 },

		// ==================== MEDICAL ====================
		new() { Id = "weapon_bandage_sh", Kind = "weapon", Name = "Bandage", Group = "Medicine", BuyCategory = "Medical", Price = 200 },
		new() { Id = "weapon_bigbandage_sh", Kind = "weapon", Name = "Big Bandage", Group = "Medicine", BuyCategory = "Medical", Price = 400 },
		new() { Id = "weapon_medkit_sh", Kind = "weapon", Name = "Medkit", Group = "Medicine", BuyCategory = "Medical", Price = 650 },
		new() { Id = "weapon_tourniquet", Kind = "weapon", Name = "Tourniquet", Group = "Medicine", BuyCategory = "Medical", Price = 150 },
		new() { Id = "weapon_painkillers", Kind = "weapon", Name = "Painkillers", Group = "Medicine", BuyCategory = "Medical", Price = 200 },
		new() { Id = "weapon_morphine", Kind = "weapon", Name = "Morphine", Group = "Medicine", BuyCategory = "Medical", Price = 1000 },
		new() { Id = "weapon_fentanyl", Kind = "weapon", Name = "Fentanyl", Group = "Medicine", BuyCategory = "Medical", Price = 2000 },
		new() { Id = "weapon_adrenaline", Kind = "weapon", Name = "Epipen", Group = "Medicine", BuyCategory = "Medical", Price = 800 },
		new() { Id = "weapon_bloodbag", Kind = "weapon", Name = "Bloodbag (O-)", Group = "Medicine", BuyCategory = "Medical", Price = 400 },
		new() { Id = "weapon_mannitol", Kind = "weapon", Name = "Mannitol", Group = "Medicine", BuyCategory = "Medical", Price = 300 },
		new() { Id = "weapon_naloxone", Kind = "weapon", Name = "Naloxone", Group = "Medicine", BuyCategory = "Medical", Price = 100 },
		new() { Id = "weapon_needle", Kind = "weapon", Name = "Decompression Needle", Group = "Medicine", BuyCategory = "Medical", Price = 50 },
		new() { Id = "weapon_betablock", Kind = "weapon", Name = "Beta-Blocker", Group = "Medicine", BuyCategory = "Medical", Price = 250 },
		new() { Id = "weapon_thiamine", Kind = "weapon", Name = "Thiamine", Group = "Medicine", BuyCategory = "Medical", Price = 150 },

		// ==================== EXPLOSIVES & GRENADES ====================
		new() { Id = "weapon_hg_grenade_tpik", Kind = "weapon", Name = "M67", Group = "Gear", BuyCategory = "Explosive", Price = 500 },
		new() { Id = "weapon_hg_rgd_tpik", Kind = "weapon", Name = "RGD-5", Group = "Gear", BuyCategory = "Explosive", Price = 450 },
		new() { Id = "weapon_hg_f1_tpik", Kind = "weapon", Name = "F1 Grenade", Group = "Gear", BuyCategory = "Explosive", Price = 550, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_type59_tpik", Kind = "weapon", Name = "Type-59 Grenade", Group = "Gear", BuyCategory = "Explosive", Price = 450, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_flashbang_tpik", Kind = "weapon", Name = "Flashbang", Group = "Gear", BuyCategory = "Explosive", Price = 250 },
		new() { Id = "weapon_hg_smokenade_tpik", Kind = "weapon", Name = "Saltpeter Smoke Bomb", Group = "Gear", BuyCategory = "Explosive", Price = 300 },
		new() { Id = "weapon_hg_molotov_tpik", Kind = "weapon", Name = "Molotov Cocktail", Group = "Gear", BuyCategory = "Explosive", Price = 450, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_pipebomb_tpik", Kind = "weapon", Name = "Pipe Bomb", Group = "Gear", BuyCategory = "Explosive", Price = 550, TeamFilter = ZTeam.Terrorist },
		new() { Id = "weapon_hg_legacy_grenade_impact", Kind = "weapon", Name = "Impact Grenade", Group = "Gear", BuyCategory = "Explosive", Price = 600 },
		new() { Id = "weapon_breachcharge", Kind = "weapon", Name = "Breach Charge", Group = "Gear", BuyCategory = "Explosive", Price = 650, TeamFilter = ZTeam.Police },
		new() { Id = "weapon_claymore", Kind = "weapon", Name = "Claymore", Group = "Gear", BuyCategory = "Explosive", Price = 800 },
		new() { Id = "weapon_hg_slam", Kind = "weapon", Name = "SLAM", Group = "Gear", BuyCategory = "Explosive", Price = 750, TeamFilter = ZTeam.Police },

		// ==================== AMMO (ALL CALIBERS + AP / HP / SLUG VARIANTS) ====================
		new() { Id = "7.62x39 mm", Kind = "ammo", Name = "7.62x39mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = "7.62x39 mm BP gzh", Kind = "ammo", Name = "7.62x39mm BP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 300, Amount = 30 },
		new() { Id = "7.62x39 mm SP", Kind = "ammo", Name = "7.62x39mm SP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 30 },
		new() { Id = "7.62x54 mm", Kind = "ammo", Name = "7.62x54mm (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 20 },
		new() { Id = "7.62x54 mm 7N26", Kind = "ammo", Name = "7.62x54mm 7N26 AP (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 250, Amount = 20 },
		new() { Id = "7.62x51 mm", Kind = "ammo", Name = "7.62x51mm (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 20 },
		new() { Id = "7.62x51 mm M993", Kind = "ammo", Name = "7.62x51mm M993 (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 300, Amount = 20 },
		new() { Id = ".338 Lapua Magnum", Kind = "ammo", Name = ".338 Lapua Magnum (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 350, Amount = 20 },
		new() { Id = "12.7x55 mm", Kind = "ammo", Name = "12.7x55mm (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 275, Amount = 20 },
		new() { Id = "9x39 mm", Kind = "ammo", Name = "9x39mm (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 175, Amount = 20 },
		new() { Id = "9x39 mm SP-6", Kind = "ammo", Name = "9x39mm SP-6 AP (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 275, Amount = 20 },
		new() { Id = ".366 TKM", Kind = "ammo", Name = ".366 TKM (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = ".366 TKM 'Geksa'", Kind = "ammo", Name = ".366 TKM Geksa (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 175, Amount = 30 },
		new() { Id = "5.56x45 mm", Kind = "ammo", Name = "5.56x45mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = "5.56x45 mm M855", Kind = "ammo", Name = "5.56x45mm M855 (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 30 },
		new() { Id = "5.56x45 mm M855A1", Kind = "ammo", Name = "5.56x45mm AP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 200, Amount = 30 },
		new() { Id = "5.56x45 mm M995", Kind = "ammo", Name = "5.56x45mm M995 AP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 325, Amount = 30 },
		new() { Id = "5.45x39 mm", Kind = "ammo", Name = "5.45x39mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = "5.45x39 mm BP 7N22", Kind = "ammo", Name = "5.45x39mm BP 7N22 (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 200, Amount = 30 },
		new() { Id = "5.45x39 mm PPBS 7N39", Kind = "ammo", Name = "5.45x39mm Igolnik (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 300, Amount = 30 },
		new() { Id = "9x19 mm Parabellum", Kind = "ammo", Name = "9x19mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 30 },
		new() { Id = "9x19 mm Green Tracer", Kind = "ammo", Name = "9x19mm Green Tracer (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = "9x19 mm QuakeMaker", Kind = "ammo", Name = "9x19mm QuakeMaker (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 30 },
		new() { Id = "9x19 mm PBP gzh", Kind = "ammo", Name = "9x19mm PBP AP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 200, Amount = 30 },
		new() { Id = "9x18 mm", Kind = "ammo", Name = "9x18mm PM (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 65, Amount = 30 },
		new() { Id = "9x18 mm PBM", Kind = "ammo", Name = "9x18mm PBM AP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 125, Amount = 30 },
		new() { Id = "9x17 mm", Kind = "ammo", Name = "9x17mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 30 },
		new() { Id = "7.65x17 mm", Kind = "ammo", Name = "7.65x17mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 30 },
		new() { Id = "7.62x25 mm", Kind = "ammo", Name = "7.62x25mm Tokarev (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 30 },
		new() { Id = "4.6x30 mm", Kind = "ammo", Name = "4.6x30mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = "4.6x30 mm AP SX", Kind = "ammo", Name = "4.6x30mm AP SX (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 200, Amount = 30 },
		new() { Id = "5.7x28 mm", Kind = "ammo", Name = "5.7x28mm (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 30 },
		new() { Id = "5.7x28 mm SS190", Kind = "ammo", Name = "5.7x28mm SS190 AP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 200, Amount = 30 },
		new() { Id = "12/70 gauge", Kind = "ammo", Name = "12/70 Gauge (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 12 },
		new() { Id = "12/70 beanbag", Kind = "ammo", Name = "12/70 Beanbag (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 25, Amount = 12 },
		new() { Id = "12/70 RIP", Kind = "ammo", Name = "12/70 RIP (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 250, Amount = 12 },
		new() { Id = "12/70 Slug", Kind = "ammo", Name = "12/70 Slug (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 12 },
		new() { Id = "20/70 gauge", Kind = "ammo", Name = "20/70 Gauge (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 12 },
		new() { Id = "20/70 Slug", Kind = "ammo", Name = "20/70 Slug (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 110, Amount = 12 },
		new() { Id = "20/70 Flechette", Kind = "ammo", Name = "20/70 Flechette (12)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 12 },
		new() { Id = "23x75 SH10", Kind = "ammo", Name = "23x75mm Shrapnel-10 (6)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 6 },
		new() { Id = "23x75 SH25", Kind = "ammo", Name = "23x75mm Shrapnel-25 (6)", Group = "Ammo", BuyCategory = "Ammo", Price = 175, Amount = 6 },
		new() { Id = "23x75 Barricade", Kind = "ammo", Name = "23x75mm Barricade Slug (6)", Group = "Ammo", BuyCategory = "Ammo", Price = 225, Amount = 6 },
		new() { Id = "23x75 Zvezda", Kind = "ammo", Name = "23x75mm Zvezda Flash (6)", Group = "Ammo", BuyCategory = "Ammo", Price = 150, Amount = 6 },
		new() { Id = ".22 Long Rifle", Kind = "ammo", Name = ".22 Long Rifle (60)", Group = "Ammo", BuyCategory = "Ammo", Price = 50, Amount = 60 },
		new() { Id = ".45 ACP", Kind = "ammo", Name = ".45 ACP (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 30 },
		new() { Id = ".45 ACP +P", Kind = "ammo", Name = ".45 ACP +P (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 125, Amount = 30 },
		new() { Id = ".45 ACP Hydro Shock", Kind = "ammo", Name = ".45 ACP Hydro-Shock (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 125, Amount = 30 },
		new() { Id = ".50 Action Express", Kind = "ammo", Name = ".50 Action Express (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 20 },
		new() { Id = ".50 Action Express Copper Solid", Kind = "ammo", Name = ".50 AE Copper (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 20 },
		new() { Id = ".50 Action Express JHP", Kind = "ammo", Name = ".50 AE JHP (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 100, Amount = 20 },
		new() { Id = ".357 Magnum", Kind = "ammo", Name = ".357 Magnum (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 20 },
		new() { Id = ".38 Special", Kind = "ammo", Name = ".38 Special (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 20 },
		new() { Id = ".40 SW", Kind = "ammo", Name = ".40 Smith & Wesson (30)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 30 },
		new() { Id = ".44 Remington Magnum", Kind = "ammo", Name = ".44 Remington Magnum (20)", Group = "Ammo", BuyCategory = "Ammo", Price = 75, Amount = 20 },
		new() { Id = "Arrow", Kind = "ammo", Name = "Arrow (5)", Group = "Ammo", BuyCategory = "Ammo", Price = 25, Amount = 5 },
		new() { Id = "Armature", Kind = "ammo", Name = "Rebar Bolt (5)", Group = "Ammo", BuyCategory = "Ammo", Price = 50, Amount = 5 },
		new() { Id = "20mm", Kind = "ammo", Name = "20mm Musket Ball (6)", Group = "Ammo", BuyCategory = "Ammo", Price = 50, Amount = 6 },
		new() { Id = ".45 Rubber", Kind = "ammo", Name = ".45 Rubber (24)", Group = "Ammo", BuyCategory = "Ammo", Price = 35, Amount = 24 },
		new() { Id = "18x45mm Traumatic", Kind = "ammo", Name = "18x45mm Traumatic (8)", Group = "Ammo", BuyCategory = "Ammo", Price = 45, Amount = 8 },
		new() { Id = "18x45mm Flash Defense", Kind = "ammo", Name = "18x45mm Flash Defense (8)", Group = "Ammo", BuyCategory = "Ammo", Price = 60, Amount = 8 },
		new() { Id = "Taser Cartridge", Kind = "ammo", Name = "Taser Cartridge (3)", Group = "Ammo", BuyCategory = "Ammo", Price = 50, Amount = 3 },
		new() { Id = "9mm PAK Blank", Kind = "ammo", Name = "9mm PAK Blank (24)", Group = "Ammo", BuyCategory = "Ammo", Price = 25, Amount = 24 },
		new() { Id = "9mm PAK Flash Defense", Kind = "ammo", Name = "9mm PAK Flash (24)", Group = "Ammo", BuyCategory = "Ammo", Price = 40, Amount = 24 },

		// ==================== TRAITOR BLACK MARKET (HOMICIDE) ====================
		new() { Id = "weapon_p22", Kind = "weapon", Name = "Walther P22 (.22 LR)", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true },
		new() { Id = "weapon_buck200knife", Kind = "weapon", Name = "Buck 120 Knife", Group = "Traitor", BuyCategory = "Traitor", Price = 1, TraitorOnly = true },
		new() { Id = "weapon_traitor_ied", Kind = "weapon", Name = "Remote IED", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true },
		new() { Id = "weapon_traitor_poison1", Kind = "weapon", Name = "Tetrodotoxin Syringe", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true },
		new() { Id = "weapon_traitor_poison2", Kind = "weapon", Name = "VX Contact Vial", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true },
		new() { Id = "weapon_traitor_poison3", Kind = "weapon", Name = "HCN Cyanide Canister", Group = "Traitor", BuyCategory = "Traitor", Price = 3, TraitorOnly = true },
		new() { Id = "weapon_traitor_poison4", Kind = "weapon", Name = "Curare Blade Vial", Group = "Traitor", BuyCategory = "Traitor", Price = 1, TraitorOnly = true },
		new() { Id = "weapon_traitor_suit", Kind = "weapon", Name = "Disguise Suit", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true },
		new() { Id = "weapon_tranquilizer", Kind = "weapon", Name = "Tranquilizer Gun", Group = "Traitor", BuyCategory = "Traitor", Price = 3, TraitorOnly = true },
		new() { Id = "weapon_hg_jam", Kind = "weapon", Name = "Door Wedge Jam", Group = "Traitor", BuyCategory = "Traitor", Price = 1, TraitorOnly = true },
		new() { Id = "weapon_traitor_poison_consumable", Kind = "weapon", Name = "Cyanide Capsule", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true },
		new() { Id = "weapon_hg_pipebomb_tpik", Kind = "weapon", Name = "Pipe Bomb", Group = "Traitor", BuyCategory = "Traitor", Price = 2, TraitorOnly = true }
	};
}

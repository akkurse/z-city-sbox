namespace ZCity;

public sealed class ZPlayerClassDef
{
	public ZPlayerClassId Id { get; init; }
	public string Name { get; init; }
	public string OutfitId { get; init; }
	public float MaxHealth { get; init; } = 100f;
	public float SpeedMul { get; init; } = 1f;
	public float StaminaExhaustMul { get; init; } = 1f;
	public bool Superfighter { get; init; }
	public bool CantCheckPulse { get; init; }
	public bool NoFreeze { get; init; }
	public bool IsDoctor { get; init; }
	public string[] DefaultArmor { get; init; } = [];
	public string[] DefaultWeapons { get; init; } = [];
}

public static class ZClassDatabase
{
	[SkipHotload] private static Dictionary<ZPlayerClassId, ZPlayerClassDef> _byId;
	public static Dictionary<ZPlayerClassId, ZPlayerClassDef> ById => _byId ??= Build();

	private static Dictionary<ZPlayerClassId, ZPlayerClassDef> Build()
	{
		var byId = new Dictionary<ZPlayerClassId, ZPlayerClassDef>();
		void Add( ZPlayerClassDef d ) => byId[d.Id] = d;

		Add( new() { Id = ZPlayerClassId.Default, Name = "Civilian", OutfitId = "civ_hoodie" } );
		Add( new() { Id = ZPlayerClassId.Doctor, Name = "Doctor", OutfitId = "cls_doctor", IsDoctor = true, DefaultWeapons = [ "weapon_medkit_sh", "weapon_bigbandage_sh", "weapon_adrenaline", "weapon_morphine", "weapon_tourniquet" ] } );
		Add( new() { Id = ZPlayerClassId.Police, Name = "Police Officer", OutfitId = "cls_police", DefaultArmor = [ "vest2" ], DefaultWeapons = [ "weapon_glock17", "weapon_taser", "weapon_handcuffs", "weapon_handcuffs_key", "weapon_hg_tonfa", "weapon_bandage_sh", "weapon_medkit_sh", "weapon_naloxone", "weapon_painkillers", "weapon_walkie_talkie" ] } );
		// NOTE: In C# ZArmorDatabase (equipment_system IDs), helmet5=SWAT Helmet and vest6=SWAT Vest (do NOT swap to helmet6/vest8!)
		Add( new() { Id = ZPlayerClassId.SWAT, Name = "SWAT Operator", OutfitId = "cls_swat", StaminaExhaustMul = 0.85f, DefaultArmor = [ "helmet5", "vest6", "balaclava", "headphones1" ], DefaultWeapons = [ "weapon_m4a1", "weapon_glock17", "weapon_hg_flashbang_tpik", "weapon_ram", "weapon_handcuffs", "weapon_handcuffs_key", "weapon_taser", "weapon_melee", "weapon_medkit_sh", "weapon_tourniquet", "weapon_walkie_talkie" ] } );
		Add( new() { Id = ZPlayerClassId.NationalGuard, Name = "National Guard", OutfitId = "cls_ng", StaminaExhaustMul = 0.85f, DefaultArmor = [ "helmet1", "vest4", "headphones1" ], DefaultWeapons = [ "weapon_m4a1", "weapon_m9beretta", "weapon_hg_grenade_tpik", "weapon_handcuffs", "weapon_handcuffs_key", "weapon_taser", "weapon_melee", "weapon_medkit_sh", "weapon_tourniquet", "weapon_adrenaline", "weapon_walkie_talkie" ] } );
		Add( new() { Id = ZPlayerClassId.CommanderForces, Name = "Commander", OutfitId = "cls_ng", StaminaExhaustMul = 0.80f, DefaultArmor = [ "helmet4", "vest1", "headphones1" ], DefaultWeapons = [ "weapon_hk416", "weapon_deagle", "weapon_medkit_sh", "weapon_tourniquet", "weapon_adrenaline", "weapon_walkie_talkie" ] } );
		Add( new() { Id = ZPlayerClassId.Terrorist, Name = "Terrorist", OutfitId = "cls_terrorist", DefaultArmor = [ "balaclava", "vest3" ], DefaultWeapons = [ "weapon_akm", "weapon_makarov", "weapon_sogknife", "weapon_hg_rgd_tpik", "weapon_bandage_sh", "weapon_painkillers" ] } );
		Add( new() { Id = ZPlayerClassId.Rebel, Name = "Rebel", OutfitId = "cls_rebel", DefaultArmor = [ "helmet1", "vest4" ], DefaultWeapons = [ "weapon_ak74", "weapon_hk_usp", "weapon_hg_crowbar", "weapon_hg_hl2nade_tpik", "weapon_medkit_sh", "weapon_bandage_sh", "weapon_walkie_talkie" ] } );
		Add( new() { Id = ZPlayerClassId.Refuge, Name = "Refugee", OutfitId = "cls_rebel", DefaultWeapons = [ "weapon_makarov", "weapon_hg_crowbar", "weapon_bandage_sh" ] } );
		Add( new() { Id = ZPlayerClassId.Bloodz, Name = "Bloodz", OutfitId = "cls_bloodz", DefaultWeapons = [ "weapon_uzi", "weapon_glock17", "weapon_bat", "weapon_bandage_sh", "weapon_tourniquet", "weapon_fentanyl" ] } );
		Add( new() { Id = ZPlayerClassId.Groove, Name = "Grove Street", OutfitId = "cls_groove", DefaultWeapons = [ "weapon_mac11", "weapon_m1911", "weapon_bat", "weapon_bandage_sh", "weapon_tourniquet", "weapon_fentanyl" ] } );
		Add( new() { Id = ZPlayerClassId.Combine, Name = "Combine Soldier", OutfitId = "cls_combine", CantCheckPulse = true, NoFreeze = true, StaminaExhaustMul = 0.75f, DefaultArmor = [ "cmb_helmet", "cmb_armor" ], DefaultWeapons = [ "weapon_osipr", "weapon_hk_usp", "weapon_hg_hl2nade_tpik", "weapon_melee" ] } );
		Add( new() { Id = ZPlayerClassId.Metrocop, Name = "Civil Protection", OutfitId = "cls_combine", CantCheckPulse = true, NoFreeze = true, DefaultArmor = [ "metrocop_helmet", "metrocop_armor" ], DefaultWeapons = [ "weapon_mp7", "weapon_hk_usp", "weapon_hg_stunstick", "weapon_handcuffs", "weapon_handcuffs_key", "weapon_bandage_sh", "weapon_bigbandage_sh", "weapon_medkit_sh", "weapon_naloxone", "weapon_tourniquet", "weapon_walkie_talkie" ] } );
		Add( new() { Id = ZPlayerClassId.Gordon, Name = "Freeman", OutfitId = "cls_rebel", CantCheckPulse = true, Superfighter = true, NoFreeze = true, MaxHealth = 100f, DefaultArmor = [ "gordon_armor", "gordon_helmet" ], DefaultWeapons = [ "weapon_osipr", "weapon_revolver357", "weapon_hg_crowbar_gordon", "weapon_hg_hl2nade_tpik", "weapon_hg_slam", "weapon_walkie_talkie" ] } );
		Add( new() { Id = ZPlayerClassId.HeadcrabZombie, Name = "Infected", OutfitId = "cls_zombie", CantCheckPulse = true, NoFreeze = true, SpeedMul = 1f, DefaultWeapons = [] } );
		Add( new() { Id = ZPlayerClassId.Slugcat, Name = "Arena Fighter", OutfitId = "civ_track", SpeedMul = 1f, StaminaExhaustMul = 0.65f, DefaultWeapons = [] } );
		Add( new() { Id = ZPlayerClassId.Furry, Name = "Assimilated", OutfitId = "cls_zombie", SpeedMul = 1f, StaminaExhaustMul = 0.75f, DefaultArmor = [ "protovisor" ], DefaultWeapons = [] } );
		return byId;
	}

	public static ZPlayerClassDef Get( ZPlayerClassId id ) => ById.GetValueOrDefault( id, ById[ZPlayerClassId.Default] );
}

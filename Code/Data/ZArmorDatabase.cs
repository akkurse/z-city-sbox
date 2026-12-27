namespace ZCity;

public sealed class ZArmorDef
{
	public string Id { get; init; }
	public string Name { get; init; }
	public ZArmorSlot Slot { get; init; }
	public float Protection { get; init; }
	public float BallisticMaterial { get; init; } = 1.0f;
	public float DurabilityMax { get; init; } = 60f;
	public float DurabilityWarranty { get; init; } = 10f;
	public float ProtectionDamageMul { get; init; } = 0.35f;
	public float PenetratedDamageMul { get; init; } = 0.78f;
	public bool NeedPunch { get; init; }
	public bool BlocksGas { get; init; }
	public bool HidesIdentity { get; init; }
	public bool IsNvg { get; init; }
	public bool MutesTinnitus { get; init; }
	public bool HasVisorOverlay { get; init; }
	public bool HasGasMaskOverlay { get; init; }
	public bool NoDrop { get; init; }
	public bool IsInbuilt { get; init; }
	public bool NoRenderFp { get; init; } = true;
	public float Weight { get; init; } = 3f;
	public string ClothingPath { get; init; }
	public Color Tint { get; init; } = Color.White;
	public string PickupModel { get; init; } = ZModels.CardboardBox;
	// Wave 2 #220 extended coverage / restriction / overlay metadata
	public bool CoversPelvis { get; init; }
	public bool CoversNeck { get; init; }
	public bool CoversArms { get; init; }
	public bool CoversLegs { get; init; }
	public bool CoversFace { get; init; }
	public bool VoiceMuffle { get; init; }
	public ZArmorSlot[] RestrictedSlots { get; init; }
	public ZPlayerClassId? WhitelistClass { get; init; }
	public float SideProtection { get; init; }
	public string OverlayMat { get; init; }
}

/// <summary>
/// Full Z-City armor & equipment definitions using exact protection classes and ballistic materials
/// from lua/homigrad/equipment_system/sh_equipment.lua and entities/*.lua.
/// </summary>
public static class ZArmorDatabase
{
	public const float ProtI = 1.5f;
	public const float ProtII = 4f;
	public const float ProtIIIA = 8f;
	public const float ProtIII = 12f;
	public const float ProtIIIPlus = 16f;
	public const float ProtIV = 22f;

	public const float MatCeramic = 3.0f;
	public const float MatTitan = 1.8f;
	public const float MatArSteel = 1.4f;
	public const float MatUhmwpe = 1.2f;
	public const float MatKevlar = 0.9f;
	public const float MatFiberglass = 5.0f;
	public const float MatPolycarbonate = 4.5f;

	[SkipHotload] private static Dictionary<string, ZArmorDef> _byId;
	[SkipHotload] private static List<ZArmorDef> _all;
	public static Dictionary<string, ZArmorDef> ById { get { EnsureInit(); return _byId; } }
	public static List<ZArmorDef> All { get { EnsureInit(); return _all; } }

	private static void EnsureInit()
	{
		if ( _byId is not null ) return;
		var byId = new Dictionary<string, ZArmorDef>( StringComparer.OrdinalIgnoreCase );
		var all = new List<ZArmorDef>();
		void Add( ZArmorDef def )
		{
			byId[def.Id] = def;
			all.Add( def );
		}
		// Helmets
		Add( new() { Id = "helmet1", Name = "ACH Helmet IIIA", Slot = ZArmorSlot.Head, Protection = ProtIIIA, BallisticMaterial = MatUhmwpe, DurabilityMax = 50, DurabilityWarranty = 10, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, Weight = 2.0f, ClothingPath = "models/citizen_clothes/hat/tactical_helmet/tactical_helmet.clothing", Tint = new Color( 0.36f, 0.42f, 0.32f ) } );
		Add( new() { Id = "helmet2", Name = "Motorcycle Helmet", Slot = ZArmorSlot.Head, Protection = 3.0f, BallisticMaterial = MatFiberglass, DurabilityMax = 50, DurabilityWarranty = 10, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 1.0f, NeedPunch = true, HidesIdentity = true, HasVisorOverlay = true, CoversFace = true, RestrictedSlots = [ ZArmorSlot.Face, ZArmorSlot.Eyes, ZArmorSlot.Ears ], Weight = 1.8f, ClothingPath = "models/citizen_clothes/hat/racer_helmet/racer_helmet.clothing", Tint = new Color( 0.16f, 0.16f, 0.2f ) } );
		Add( new() { Id = "helmet3", Name = "Riot Helmet", Slot = ZArmorSlot.Head, Protection = ProtII, BallisticMaterial = MatPolycarbonate, DurabilityMax = 80, DurabilityWarranty = 40, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, HasVisorOverlay = true, CoversFace = true, Weight = 1.6f, ClothingPath = "models/citizen_clothes/hat/tactical_helmet/tactical_helmet.clothing", Tint = new Color( 0.12f, 0.18f, 0.32f ) } );
		Add( new() { Id = "helmet4", Name = "HighCom Striker ACHHC IIIA", Slot = ZArmorSlot.Head, Protection = ProtIIIA, BallisticMaterial = MatUhmwpe, DurabilityMax = 50, DurabilityWarranty = 10, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, Weight = 1.3f, ClothingPath = "models/citizen_clothes/hat/tactical_helmet/tactical_helmet.clothing", Tint = new Color( 0.56f, 0.50f, 0.38f ) } );
		Add( new() { Id = "helmet5", Name = "SWAT Ballistic Helmet", Slot = ZArmorSlot.Head, Protection = ProtIIIA, BallisticMaterial = MatUhmwpe, DurabilityMax = 50, DurabilityWarranty = 10, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, Weight = 1.7f, ClothingPath = "models/citizen_clothes/hat/tactical_helmet/tactical_helmet.clothing", Tint = new Color( 0.12f, 0.14f, 0.18f ) } );
		Add( new() { Id = "helmet6", Name = "SSh-68 Steel Helmet", Slot = ZArmorSlot.Head, Protection = ProtII, BallisticMaterial = MatArSteel, DurabilityMax = 50, DurabilityWarranty = 10, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, Weight = 1.8f, ClothingPath = "models/citizen_clothes/hat/war_helmet/war_helmet.clothing", Tint = new Color( 0.28f, 0.36f, 0.24f ) } );
		Add( new() { Id = "helmet7", Name = "Pot", Slot = ZArmorSlot.Head, Protection = 2.4f, BallisticMaterial = MatArSteel, DurabilityMax = 25, DurabilityWarranty = 4, ProtectionDamageMul = 0.55f, NeedPunch = true, HasVisorOverlay = true, OverlayMat = "sprites/mat_jack_hmcd_helmover", Weight = 1.0f, ClothingPath = "models/citizen_clothes/hat/war_helmet/war_helmet.clothing", Tint = new Color( 0.62f, 0.64f, 0.66f ) } );
		Add( new() { Id = "gordon_helmet", Name = "HEV Suit Helmet", Slot = ZArmorSlot.Head, Protection = ProtIIIPlus, BallisticMaterial = MatTitan, DurabilityMax = 140, DurabilityWarranty = 18, ProtectionDamageMul = 0.22f, NeedPunch = true, HidesIdentity = true, BlocksGas = true, CoversFace = true, WhitelistClass = ZPlayerClassId.Gordon, RestrictedSlots = [ ZArmorSlot.Face, ZArmorSlot.Eyes, ZArmorSlot.Ears ], Weight = 2.2f, ClothingPath = "models/citizen_clothes/hat/scifi_trooper_helmet/scifi_trooper_helmet.clothing", Tint = new Color( 0.9f, 0.45f, 0.08f ) } );
		Add( new() { Id = "cmb_helmet", Name = "Combine Helmet", Slot = ZArmorSlot.Head, Protection = ProtIII, BallisticMaterial = MatTitan, DurabilityMax = 100, DurabilityWarranty = 12, ProtectionDamageMul = 0.25f, HidesIdentity = true, BlocksGas = true, CoversFace = true, RestrictedSlots = [ ZArmorSlot.Face, ZArmorSlot.Eyes, ZArmorSlot.Ears ], NoDrop = true, IsInbuilt = true, Weight = 0f } );
		Add( new() { Id = "metrocop_helmet", Name = "Metrocop Mask", Slot = ZArmorSlot.Head, Protection = ProtII, BallisticMaterial = MatKevlar, DurabilityMax = 50, DurabilityWarranty = 8, ProtectionDamageMul = 0.38f, HidesIdentity = true, BlocksGas = true, CoversFace = true, RestrictedSlots = [ ZArmorSlot.Face, ZArmorSlot.Eyes, ZArmorSlot.Ears ], NoDrop = true, IsInbuilt = true, Weight = 0f } );
		Add( new() { Id = "protovisor", Name = "Protogen Visor", Slot = ZArmorSlot.Head, Protection = ProtII, BallisticMaterial = MatPolycarbonate, DurabilityMax = 40, DurabilityWarranty = 10, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, CoversFace = true, RestrictedSlots = [ ZArmorSlot.Face, ZArmorSlot.Eyes, ZArmorSlot.Ears ], NoDrop = true, IsInbuilt = true, Weight = 0f } );

		// Face / Masks
		Add( new() { Id = "gasmask1", Name = "M40 Gas Mask", Slot = ZArmorSlot.Face, Protection = ProtI, BallisticMaterial = MatPolycarbonate, DurabilityMax = 10, DurabilityWarranty = 9, ProtectionDamageMul = 1.0f, PenetratedDamageMul = 1.0f, NeedPunch = true, BlocksGas = true, HidesIdentity = true, HasGasMaskOverlay = true, CoversFace = true, VoiceMuffle = true, RestrictedSlots = [ ZArmorSlot.Eyes ], Weight = 0.5f, ClothingPath = "models/citizen_clothes/hat/gasmask/gasmask.clothing" } );
		Add( new() { Id = "mask1", Name = "Ballistic Mask NIJ IIIA", Slot = ZArmorSlot.Face, Protection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 50, DurabilityWarranty = 25, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, HidesIdentity = true, HasVisorOverlay = true, CoversFace = true, VoiceMuffle = true, OverlayMat = "sprites/mat_jack_hmcd_narrow", RestrictedSlots = [ ZArmorSlot.Head, ZArmorSlot.Eyes ], Weight = 1.2f, ClothingPath = "models/citizen_clothes/hat/balaclava/balaclava.clothing", Tint = new Color( 0.18f, 0.2f, 0.22f ) } );
		Add( new() { Id = "mask2", Name = "Steel Welding Mask", Slot = ZArmorSlot.Face, Protection = ProtIIIA, BallisticMaterial = MatArSteel, DurabilityMax = 70, DurabilityWarranty = 35, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, HidesIdentity = true, HasVisorOverlay = true, CoversFace = true, VoiceMuffle = true, OverlayMat = "sprites/mat_jack_hmcd_narrow", RestrictedSlots = [ ZArmorSlot.Head, ZArmorSlot.Eyes ], Weight = 2.6f, ClothingPath = "models/citizen_clothes/hat/balaclava/balaclava.clothing", Tint = new Color( 0.25f, 0.25f, 0.28f ) } );
		Add( new() { Id = "balaclava", Name = "Balaclava", Slot = ZArmorSlot.Face, Protection = 0f, BallisticMaterial = 1f, DurabilityMax = 10, DurabilityWarranty = 2, HidesIdentity = true, Weight = 0.2f, ClothingPath = "models/citizen_clothes/hat/balaclava/balaclava.clothing", Tint = new Color( 0.1f, 0.1f, 0.12f ) } );

		// Eyes / Ears
		Add( new() { Id = "nvg1", Name = "GPNVG-18 Night Vision", Slot = ZArmorSlot.Eyes, Protection = ProtII, BallisticMaterial = MatUhmwpe, DurabilityMax = 20, DurabilityWarranty = 0, ProtectionDamageMul = 0.60f, PenetratedDamageMul = 0.90f, NeedPunch = true, IsNvg = true, Weight = 1.5f, ClothingPath = "models/citizen_clothes/glasses/nerdy_glasses/nerdy_glasses.clothing" } );
		Add( new() { Id = "headphones1", Name = "MSA Sordin Supreme PRO-X/L", Slot = ZArmorSlot.Ears, Protection = 0f, BallisticMaterial = MatPolycarbonate, DurabilityMax = 15, DurabilityWarranty = 3, MutesTinnitus = true, Weight = 1.0f, ClothingPath = "models/citizen_clothes/hat/headphones/models/headphones.clothing" } );

		// Body Armor / Vests
		Add( new() { Id = "vest1", Name = "Plate Body Armor IV", Slot = ZArmorSlot.Torso, Protection = ProtIV, SideProtection = ProtII, BallisticMaterial = MatCeramic, DurabilityMax = 170, DurabilityWarranty = 70, ProtectionDamageMul = 0.40f, PenetratedDamageMul = 0.70f, NoRenderFp = false, Weight = 10.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest_army.clothing", Tint = new Color( 0.42f, 0.38f, 0.30f ) } );
		Add( new() { Id = "vest2", Name = "Police Riot Vest", Slot = ZArmorSlot.Torso, Protection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 60, DurabilityWarranty = 25, ProtectionDamageMul = 0.40f, PenetratedDamageMul = 1.0f, CoversPelvis = true, NoRenderFp = false, Weight = 3.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.12f, 0.18f, 0.34f ) } );
		Add( new() { Id = "vest3", Name = "Kevlar IIIA Vest", Slot = ZArmorSlot.Torso, Protection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 60, DurabilityWarranty = 25, ProtectionDamageMul = 0.40f, PenetratedDamageMul = 0.80f, NoRenderFp = false, Weight = 5.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.18f, 0.18f, 0.20f ) } );
		Add( new() { Id = "vest4", Name = "Kevlar III Vest", Slot = ZArmorSlot.Torso, Protection = ProtIII, BallisticMaterial = MatArSteel, DurabilityMax = 90, DurabilityWarranty = 55, ProtectionDamageMul = 0.40f, PenetratedDamageMul = 0.60f, NoRenderFp = false, Weight = 8.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.28f, 0.32f, 0.26f ) } );
		Add( new() { Id = "vest5", Name = "MF-UNTAR Body Armor", Slot = ZArmorSlot.Torso, Protection = ProtIII, SideProtection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 60, DurabilityWarranty = 25, ProtectionDamageMul = 0.40f, PenetratedDamageMul = 0.80f, NoRenderFp = false, Weight = 8.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.20f, 0.45f, 0.82f ) } );
		Add( new() { Id = "vest6", Name = "SWAT Ballistic Vest", Slot = ZArmorSlot.Torso, Protection = ProtIIIPlus, SideProtection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 60, DurabilityWarranty = 25, ProtectionDamageMul = 0.70f, PenetratedDamageMul = 1.0f, CoversPelvis = true, NoRenderFp = false, Weight = 8.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.10f, 0.12f, 0.16f ) } );
		Add( new() { Id = "vest7", Name = "6B13 Flora", Slot = ZArmorSlot.Torso, Protection = ProtIII, BallisticMaterial = MatTitan, DurabilityMax = 95, DurabilityWarranty = 16, ProtectionDamageMul = 0.25f, PenetratedDamageMul = 0.70f, CoversNeck = true, CoversArms = true, NoRenderFp = false, Weight = 8.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest_army.clothing", Tint = new Color( 0.26f, 0.34f, 0.22f ) } );
		Add( new() { Id = "vest8", Name = "PACA Soft Armor", Slot = ZArmorSlot.Torso, Protection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 55, DurabilityWarranty = 10, ProtectionDamageMul = 0.34f, PenetratedDamageMul = 0.80f, NoRenderFp = false, Weight = 4.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.16f, 0.16f, 0.18f ) } );
		Add( new() { Id = "ego_equalizer", Name = "[HE] Equalizer", Slot = ZArmorSlot.Torso, Protection = 0f, BallisticMaterial = MatKevlar, DurabilityMax = 100, DurabilityWarranty = 10, NoRenderFp = false, Weight = 8.0f, ClothingPath = "models/citizen_clothes/vest/tactical_vest/models/tactical_vest.clothing", Tint = new Color( 0.85f, 0.85f, 0.9f ) } );
		Add( new() { Id = "gordon_armor", Name = "HEV Mark V Suit", Slot = ZArmorSlot.Torso, Protection = ProtIV, BallisticMaterial = MatTitan, DurabilityMax = 200, DurabilityWarranty = 25, ProtectionDamageMul = 0.18f, PenetratedDamageMul = 0.55f, CoversPelvis = true, CoversArms = true, CoversLegs = true, NoDrop = true, IsInbuilt = true, Weight = 0f } );
		Add( new() { Id = "cmb_armor", Name = "Combine Overwatch Armor", Slot = ZArmorSlot.Torso, Protection = ProtIV, BallisticMaterial = MatTitan, DurabilityMax = 160, DurabilityWarranty = 20, ProtectionDamageMul = 0.22f, PenetratedDamageMul = 0.62f, CoversPelvis = true, CoversArms = true, CoversLegs = true, NoDrop = true, IsInbuilt = true, Weight = 0f } );
		Add( new() { Id = "metrocop_armor", Name = "Civil Protection Vest", Slot = ZArmorSlot.Torso, Protection = ProtIIIA, BallisticMaterial = MatKevlar, DurabilityMax = 70, DurabilityWarranty = 10, ProtectionDamageMul = 0.34f, PenetratedDamageMul = 0.78f, NoDrop = true, IsInbuilt = true, Weight = 0f } );

		// Backpack
		Add( new() { Id = "backpack1", Name = "Tactical Backpack", Slot = ZArmorSlot.Backpack, Protection = ProtI, BallisticMaterial = MatKevlar, DurabilityMax = 25, DurabilityWarranty = 5, NoRenderFp = false, Weight = 2.0f } );
		_all = all;
		_byId = byId;
	}

	public static ZArmorDef Get( string id ) => string.IsNullOrEmpty( id ) ? null : ById.GetValueOrDefault( id );
}

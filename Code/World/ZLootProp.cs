namespace ZCity;

public enum ZLootPropMaterialKind
{
	Cardboard = 0,
	WoodCrate = 1,
	WoodFurniture = 2,
	Plastic = 3,
	Metal = 4
}

public readonly record struct ZLootPropDef(
	string ShortName,
	string SourceModel,
	string VmdlPath,
	int Size,
	string Category,
	ZLootPropMaterialKind MaterialKind,
	float MaxHealth,
	float Mass,
	Vector3 BoundsMins,
	Vector3 BoundsMaxs,
	int SkinCount = 1 )
{
	public Vector3 BoundsCenter => (BoundsMins + BoundsMaxs) * 0.5f;
	public Vector3 BoundsSize => new(
		MathF.Max( BoundsMaxs.x - BoundsMins.x, 4f ),
		MathF.Max( BoundsMaxs.y - BoundsMins.y, 4f ),
		MathF.Max( BoundsMaxs.z - BoundsMins.z, 4f ) );
	public float HorizontalRadius => MathF.Max( MathF.Max( BoundsSize.x, BoundsSize.y ) * 0.5f, 4f );
}

/// <summary>
/// 1:1 GitHub Z-City (sv_lootspawn.lua) lootable container catalog and map-prop lookup.
/// Embeds exact measured Source 1 bounds so headless dedicated servers align colliders and floor snaps accurately.
/// </summary>
public static class ZLootPropCatalog
{
	public readonly record struct MapPropMeta( int Size, string Category, ZLootPropMaterialKind MaterialKind, float MaxHealth );

	public static readonly ZLootPropDef[] SpawnableProps =
	[
		new( "wood_crate001a", "models/props_junk/wood_crate001a.mdl", "zcity_pack/models/props_junk/wood_crate001a.vmdl", 8, "all", ZLootPropMaterialKind.WoodCrate, 80f, 32f, new( -19.98f, -20.08f, -20.01f ), new( 20.23f, 20.08f, 20.01f ), 2 ),
		new( "briefcase001a", "models/props_c17/briefcase001a.mdl", "zcity_pack/models/props_c17/briefcase001a.vmdl", 2, "instruments", ZLootPropMaterialKind.Cardboard, 35f, 10f, new( -9.54f, -3.99f, -8.63f ), new( 9.54f, 3.99f, 8.63f ), 1 ),
		new( "bluebarrel001", "models/props_borealis/bluebarrel001.mdl", "zcity_pack/models/props_borealis/bluebarrel001.vmdl", 8, "all", ZLootPropMaterialKind.Plastic, 0f, 30f, new( -14.35f, -14.35f, -25.88f ), new( 14.35f, 14.35f, 25.88f ), 1 ),
		new( "furniturecupboard001a", "models/props_c17/furniturecupboard001a.mdl", "zcity_pack/models/props_c17/furniturecupboard001a.vmdl", 5, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 26f, new( -10.67f, -28.70f, -5.35f ), new( 6.97f, 6.70f, 25.02f ), 1 ),
		new( "furnituredrawer001a", "models/props_c17/furnituredrawer001a.mdl", "zcity_pack/models/props_c17/furnituredrawer001a.vmdl", 5, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 32f, new( -13.81f, -23.52f, -19.80f ), new( 13.96f, 22.90f, 19.80f ), 1 ),
		new( "furnituredrawer002a", "models/props_c17/furnituredrawer002a.mdl", "zcity_pack/models/props_c17/furnituredrawer002a.vmdl", 2, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 20f, new( -9.30f, -15.77f, -16.59f ), new( 9.30f, 15.77f, 16.59f ), 1 ),
		new( "furnituredrawer003a", "models/props_c17/furnituredrawer003a.mdl", "zcity_pack/models/props_c17/furnituredrawer003a.vmdl", 3, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 18f, new( -6.36f, -6.94f, -22.21f ), new( 6.36f, 6.94f, 22.21f ), 1 ),
		new( "furnituredresser001a", "models/props_c17/furnituredresser001a.mdl", "zcity_pack/models/props_c17/furnituredresser001a.vmdl", 10, "weapons", ZLootPropMaterialKind.WoodFurniture, 110f, 58f, new( -17.29f, -27.87f, -40.34f ), new( 16.91f, 27.76f, 40.34f ), 1 ),
		new( "furniturefridge001a", "models/props_c17/furniturefridge001a.mdl", "zcity_pack/models/props_c17/furniturefridge001a.vmdl", 7, "food", ZLootPropMaterialKind.Metal, 0f, 60f, new( -5.70f, -14.34f, -36.88f ), new( 23.80f, 13.28f, 22.75f ), 1 ),
		new( "furniturestove001a", "models/props_c17/furniturestove001a.mdl", "zcity_pack/models/props_c17/furniturestove001a.vmdl", 4, "food", ZLootPropMaterialKind.Metal, 0f, 50f, new( -17.44f, -26.45f, -20.05f ), new( 17.46f, 25.83f, 20.05f ), 1 ),
		new( "furniturewashingmachine001a", "models/props_c17/furniturewashingmachine001a.mdl", "zcity_pack/models/props_c17/furniturewashingmachine001a.vmdl", 6, "all", ZLootPropMaterialKind.Metal, 0f, 55f, new( -13.69f, -13.69f, -21.92f ), new( 13.69f, 13.69f, 21.92f ), 1 ),
		new( "oildrum001", "models/props_c17/oildrum001.mdl", "zcity_pack/models/props_c17/oildrum001.vmdl", 8, "all", ZLootPropMaterialKind.Metal, 0f, 42f, new( -14.50f, -14.50f, 0.00f ), new( 14.50f, 14.50f, 45.00f ), 6 ),
		new( "furniture_desk01a", "models/props_interiors/furniture_desk01a.mdl", "zcity_pack/models/props_interiors/furniture_desk01a.vmdl", 4, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 38f, new( -18.21f, -33.87f, -19.64f ), new( 18.21f, 33.87f, 19.64f ), 1 ),
		new( "cardboard_box001a", "models/props_junk/cardboard_box001a.mdl", "zcity_pack/models/props_junk/cardboard_box001a.vmdl", 6, "all", ZLootPropMaterialKind.Cardboard, 35f, 14f, new( -16.15f, -19.36f, -11.99f ), new( 16.15f, 19.36f, 11.99f ), 1 ),
		new( "cardboard_box001b", "models/props_junk/cardboard_box001b.mdl", "zcity_pack/models/props_junk/cardboard_box001b.vmdl", 6, "all", ZLootPropMaterialKind.Cardboard, 35f, 14f, new( -17.26f, -22.05f, -13.45f ), new( 17.26f, 22.05f, 13.45f ), 1 ),
		new( "cardboard_box002a", "models/props_junk/cardboard_box002a.mdl", "zcity_pack/models/props_junk/cardboard_box002a.vmdl", 6, "all", ZLootPropMaterialKind.Cardboard, 35f, 14f, new( -16.15f, -19.36f, -11.99f ), new( 16.15f, 19.36f, 11.99f ), 1 ),
		new( "cardboard_box002b", "models/props_junk/cardboard_box002b.mdl", "zcity_pack/models/props_junk/cardboard_box002b.vmdl", 6, "all", ZLootPropMaterialKind.Cardboard, 35f, 14f, new( -19.70f, -22.59f, -13.14f ), new( 19.70f, 22.59f, 13.14f ), 1 ),
		new( "cardboard_box003a", "models/props_junk/cardboard_box003a.mdl", "zcity_pack/models/props_junk/cardboard_box003a.vmdl", 6, "all", ZLootPropMaterialKind.Cardboard, 35f, 12f, new( -5.19f, -13.68f, -9.64f ), new( 16.15f, 16.40f, 4.27f ), 1 ),
		new( "cardboard_box003b", "models/props_junk/cardboard_box003b.mdl", "zcity_pack/models/props_junk/cardboard_box003b.vmdl", 6, "all", ZLootPropMaterialKind.Cardboard, 35f, 12f, new( -13.02f, -18.35f, -7.83f ), new( 13.02f, 18.35f, 7.83f ), 1 ),
		new( "cardboard_box004a", "models/props_junk/cardboard_box004a.mdl", "zcity_pack/models/props_junk/cardboard_box004a.vmdl", 1, "all", ZLootPropMaterialKind.Cardboard, 35f, 10f, new( -5.92f, -5.36f, -4.04f ), new( 5.92f, 5.36f, 4.04f ), 1 ),
		new( "trashbin01a", "models/props_junk/trashbin01a.mdl", "zcity_pack/models/props_junk/trashbin01a.vmdl", 7, "trash", ZLootPropMaterialKind.Plastic, 0f, 18f, new( -12.98f, -11.77f, -20.01f ), new( 12.98f, 11.77f, 20.01f ), 1 ),
		new( "trashcan_indoor001a", "models/props_trainstation/trashcan_indoor001a.mdl", "zcity_pack/models/props_trainstation/trashcan_indoor001a.vmdl", 7, "trash", ZLootPropMaterialKind.Metal, 0f, 34f, new( -16.82f, -17.08f, -20.03f ), new( 16.82f, 17.08f, 34.63f ), 1 ),
		new( "wood_crate001a_damaged", "models/props_junk/wood_crate001a_damaged.mdl", "zcity_pack/models/props_junk/wood_crate001a_damaged.vmdl", 8, "all", ZLootPropMaterialKind.WoodCrate, 80f, 30f, new( -21.15f, -20.40f, -20.01f ), new( 21.72f, 21.01f, 20.62f ), 2 ),
		new( "wood_crate001a_damagedmax", "models/props_junk/wood_crate001a_damagedmax.mdl", "zcity_pack/models/props_junk/wood_crate001a_damagedmax.vmdl", 8, "all", ZLootPropMaterialKind.WoodCrate, 80f, 28f, new( -23.66f, -21.18f, -20.00f ), new( 20.23f, 21.54f, 20.99f ), 2 ),
		new( "wood_crate002a", "models/props_junk/wood_crate002a.mdl", "zcity_pack/models/props_junk/wood_crate002a.vmdl", 8, "all", ZLootPropMaterialKind.WoodCrate, 80f, 40f, new( -20.14f, -33.90f, -20.08f ), new( 20.29f, 33.90f, 20.08f ), 2 ),
		new( "dogobject_wood_crate001a_damagedmax", "models/props_lab/dogobject_wood_crate001a_damagedmax.mdl", "zcity_pack/models/props_lab/dogobject_wood_crate001a_damagedmax.vmdl", 9, "all", ZLootPropMaterialKind.WoodCrate, 80f, 30f, new( -23.66f, -21.18f, -20.00f ), new( 20.23f, 21.54f, 20.99f ), 2 ),
		new( "filecabinet02", "models/props_lab/filecabinet02.mdl", "zcity_pack/models/props_lab/filecabinet02.vmdl", 5, "instruments", ZLootPropMaterialKind.Metal, 0f, 32f, new( -16.56f, -10.75f, -15.03f ), new( 16.32f, 10.66f, 15.11f ), 1 ),
		new( "controlroom_filecabinet002a", "models/props_wasteland/controlroom_filecabinet002a.mdl", "zcity_pack/models/props_wasteland/controlroom_filecabinet002a.vmdl", 6, "instruments", ZLootPropMaterialKind.Metal, 0f, 48f, new( -15.38f, -11.44f, -34.83f ), new( 14.61f, 11.36f, 34.88f ), 1 ),
		new( "controlroom_storagecloset001a", "models/props_wasteland/controlroom_storagecloset001a.mdl", "zcity_pack/models/props_wasteland/controlroom_storagecloset001a.vmdl", 10, "weapons", ZLootPropMaterialKind.Metal, 0f, 65f, new( -16.47f, -24.78f, -43.52f ), new( 17.79f, 24.78f, 43.52f ), 1 ),
		new( "controlroom_storagecloset001b", "models/props_wasteland/controlroom_storagecloset001b.mdl", "zcity_pack/models/props_wasteland/controlroom_storagecloset001b.vmdl", 10, "weapons", ZLootPropMaterialKind.Metal, 0f, 65f, new( -16.57f, -24.69f, -43.36f ), new( 18.83f, 24.69f, 43.36f ), 1 ),
		new( "suitcase001a", "models/props_c17/suitcase001a.mdl", "zcity_pack/models/props_c17/suitcase001a.vmdl", 3, "instruments", ZLootPropMaterialKind.Cardboard, 35f, 12f, new( -15.89f, -6.08f, -9.97f ), new( 15.89f, 6.08f, 9.36f ), 1 ),
		new( "furniture_vanity01a", "models/props_interiors/furniture_vanity01a.mdl", "zcity_pack/models/props_interiors/furniture_vanity01a.vmdl", 2, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 34f, new( -12.24f, -27.48f, -35.15f ), new( 12.41f, 27.74f, 35.15f ), 1 ),
		new( "furniture_cabinetdrawer01a", "models/props_interiors/furniture_cabinetdrawer01a.mdl", "zcity_pack/models/props_interiors/furniture_cabinetdrawer01a.vmdl", 4, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 36f, new( -11.39f, -28.33f, -29.19f ), new( 11.39f, 28.33f, 29.19f ), 1 ),
		new( "furniture_cabinetdrawer02a", "models/props_interiors/furniture_cabinetdrawer02a.mdl", "zcity_pack/models/props_interiors/furniture_cabinetdrawer02a.vmdl", 4, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f, 36f, new( -10.37f, -21.00f, -39.02f ), new( 10.37f, 21.00f, 39.02f ), 1 ),
		new( "item_item_crate", "models/items/item_item_crate.mdl", "zcity_pack/models/items/item_item_crate.vmdl", 1, "weapons", ZLootPropMaterialKind.WoodCrate, 80f, 22f, new( -15.02f, -16.98f, 0.00f ), new( 16.98f, 15.02f, 24.00f ), 1 ),
		new( "w_suitcase_passenger", "models/weapons/w_suitcase_passenger.mdl", "zcity_pack/models/weapons/w_suitcase_passenger.vmdl", 3, "instruments", ZLootPropMaterialKind.Cardboard, 35f, 11f, new( -3.57f, -12.57f, -17.90f ), new( 3.57f, 12.57f, 0.93f ), 1 ),
		new( "cardboard_box01", "models/props/cs_office/cardboard_box01.mdl", "zcity_pack/models/props/cs_office/cardboard_box01.vmdl", 4, "all", ZLootPropMaterialKind.Cardboard, 35f, 12f, new( -12.63f, -11.72f, 0.02f ), new( 12.33f, 11.75f, 19.32f ), 1 ),
		new( "cardboard_box02", "models/props/cs_office/cardboard_box02.mdl", "zcity_pack/models/props/cs_office/cardboard_box02.vmdl", 4, "all", ZLootPropMaterialKind.Cardboard, 35f, 10f, new( -6.25f, -7.06f, 0.00f ), new( 6.27f, 6.67f, 10.51f ), 1 ),
		new( "cardboard_box03", "models/props/cs_office/cardboard_box03.mdl", "zcity_pack/models/props/cs_office/cardboard_box03.vmdl", 4, "all", ZLootPropMaterialKind.Cardboard, 35f, 11f, new( -6.40f, -12.68f, 0.00f ), new( 6.22f, 12.38f, 13.92f ), 1 ),
		new( "file_cabinet1", "models/props/cs_office/file_cabinet1.mdl", "zcity_pack/models/props/cs_office/file_cabinet1.vmdl", 6, "instruments", ZLootPropMaterialKind.Metal, 0f, 52f, new( -13.69f, -10.50f, 0.00f ), new( 13.69f, 10.50f, 63.00f ), 1 ),
		new( "file_cabinet2", "models/props/cs_office/file_cabinet2.mdl", "zcity_pack/models/props/cs_office/file_cabinet2.vmdl", 6, "instruments", ZLootPropMaterialKind.Metal, 0f, 50f, new( -10.12f, -7.95f, 0.00f ), new( 10.12f, 7.95f, 63.00f ), 1 ),
		new( "file_cabinet3", "models/props/cs_office/file_cabinet3.mdl", "zcity_pack/models/props/cs_office/file_cabinet3.vmdl", 6, "instruments", ZLootPropMaterialKind.Metal, 0f, 44f, new( -9.97f, -9.94f, 0.00f ), new( 10.99f, 9.94f, 46.48f ), 1 ),
		new( "trash_can", "models/props/cs_office/trash_can.mdl", "zcity_pack/models/props/cs_office/trash_can.vmdl", 6, "trash", ZLootPropMaterialKind.Metal, 0f, 16f, new( -10.56f, -8.07f, -0.09f ), new( 10.96f, 7.04f, 22.34f ), 1 ),
		new( "crate_extrasmallmill", "models/props/cs_militia/crate_extrasmallmill.mdl", "zcity_pack/models/props/cs_militia/crate_extrasmallmill.vmdl", 4, "instruments", ZLootPropMaterialKind.WoodCrate, 80f, 44f, new( -24.24f, -24.20f, -0.20f ), new( 24.25f, 24.22f, 47.84f ), 1 ),
		new( "crate_extrasmall", "models/props/de_nuke/crate_extrasmall.mdl", "zcity_pack/models/props/de_nuke/crate_extrasmall.vmdl", 4, "instruments", ZLootPropMaterialKind.WoodCrate, 80f, 44f, new( -24.24f, -24.20f, -0.20f ), new( 24.25f, 24.22f, 47.84f ), 1 )
	];

	private static readonly Dictionary<string, MapPropMeta> MapPropLookup = BuildMapPropLookup();

	private static Dictionary<string, MapPropMeta> BuildMapPropLookup()
	{
		var d = new Dictionary<string, MapPropMeta>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < SpawnableProps.Length; i++ )
		{
			var p = SpawnableProps[i];
			d[p.ShortName] = new MapPropMeta( p.Size, p.Category, p.MaterialKind, p.MaxHealth );
		}

		// Map-only static container props from sv_lootspawn.lua (tbl[3] == true)
		d["display_cooler01a"] = new( 8, "food", ZLootPropMaterialKind.Metal, 0f );
		d["lockers001a"] = new( 9, "weapons", ZLootPropMaterialKind.Metal, 0f );
		d["breendesk"] = new( 3, "instruments", ZLootPropMaterialKind.WoodFurniture, 0f );
		d["vendingmachinesoda01a"] = new( 10, "food", ZLootPropMaterialKind.Metal, 0f );
		d["trashdumpster01a"] = new( 10, "trash", ZLootPropMaterialKind.Metal, 0f );
		d["kitchen_fridge001a"] = new( 10, "food", ZLootPropMaterialKind.Metal, 0f );
		d["kitchen_counter001c"] = new( 9, "food", ZLootPropMaterialKind.WoodFurniture, 0f );
		d["file_cabinet1_group"] = new( 8, "instruments", ZLootPropMaterialKind.Metal, 0f );
		d["boxes_garage_lower"] = new( 10, "all", ZLootPropMaterialKind.Cardboard, 0f );
		d["footlocker01_closed"] = new( 8, "all", ZLootPropMaterialKind.Metal, 0f );
		d["crate_extralargemill"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 0f );
		d["crate_stackmill"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 0f );
		d["boxes_garage"] = new( 10, "all", ZLootPropMaterialKind.Cardboard, 0f );
		d["boxes_frontroom"] = new( 10, "all", ZLootPropMaterialKind.Cardboard, 0f );
		d["bar01"] = new( 10, "all", ZLootPropMaterialKind.WoodFurniture, 0f );
		d["washer_box"] = new( 8, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["washer_box2"] = new( 8, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["dryer_box"] = new( 8, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["dryer_box2"] = new( 8, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["box_stack1"] = new( 10, "all", ZLootPropMaterialKind.Cardboard, 0f );
		d["box_stack2"] = new( 10, "all", ZLootPropMaterialKind.Cardboard, 0f );
		d["crates_indoor"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 0f );
		d["crates_outdoor"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 0f );
		d["woodbarrel001"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		d["wine_barrel"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		d["item_item_crate_dynamic"] = new( 6, "weapons", ZLootPropMaterialKind.WoodCrate, 80f );
		d["cardboard_box001a_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["cardboard_box001b_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["cardboard_box002a_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["cardboard_box002b_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["cardboard_box003a_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["cardboard_box003b_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["cardboard_box004a_present"] = new( 6, "all", ZLootPropMaterialKind.Cardboard, 35f );
		d["woodbarrel001_gleb"] = new( 10, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		d["furnituredrawer001c"] = new( 5, "instruments", ZLootPropMaterialKind.WoodFurniture, 60f );
		d["wood_crate001a_half"] = new( 4, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		d["wood_crate002a_half"] = new( 4, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		d["wood_crate003a"] = new( 8, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		d["microwave01"] = new( 4, "food", ZLootPropMaterialKind.Metal, 0f );
		d["microwave"] = new( 4, "food", ZLootPropMaterialKind.Metal, 0f );
		d["stove01"] = new( 6, "food", ZLootPropMaterialKind.Metal, 0f );
		d["refrigerator01"] = new( 8, "food", ZLootPropMaterialKind.Metal, 0f );
		d["kitchen_stove001a"] = new( 7, "food", ZLootPropMaterialKind.Metal, 0f );
		d["kitchen_stove002a"] = new( 7, "food", ZLootPropMaterialKind.Metal, 0f );
		d["crate"] = new( 8, "all", ZLootPropMaterialKind.WoodCrate, 80f );
		return d;
	}

	public static ZLootPropDef GetByIndex( int index )
	{
		if ( index < 0 || index >= SpawnableProps.Length ) return SpawnableProps[0];
		return SpawnableProps[index];
	}

	public static bool TryMatchMapProp( string modelPathLower, out int size, out string category, out ZLootPropMaterialKind matKind, out float maxHealth )
	{
		size = 6;
		category = "all";
		matKind = ZLootPropMaterialKind.WoodCrate;
		maxHealth = 0f;
		if ( string.IsNullOrEmpty( modelPathLower ) ) return false;

		string p = modelPathLower.Replace( '\\', '/' );
		int slash = p.LastIndexOf( '/' );
		string file = slash >= 0 ? p[(slash + 1)..] : p;
		if ( file.EndsWith( ".vmdl_c", StringComparison.OrdinalIgnoreCase ) ) file = file[..^7];
		else if ( file.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) file = file[..^5];
		else if ( file.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) ) file = file[..^4];

		// Guard against false positive on generic "crate" inside unrelated map asset names
		if ( !MapPropLookup.TryGetValue( file, out var meta ) ) return false;
		if ( file == "crate" && !p.EndsWith( "models/crate.vmdl", StringComparison.OrdinalIgnoreCase ) && !p.EndsWith( "models/crate.mdl", StringComparison.OrdinalIgnoreCase ) )
			return false;

		size = meta.Size;
		category = meta.Category;
		matKind = meta.MaterialKind;
		maxHealth = meta.MaxHealth;
		return true;
	}
}

/// <summary>
/// Networked lootable physics container prop (matching GitHub Z-City loot_boxes).
/// Renders dynamic props on a local NetworkMode.Never child so materials never conflict with networking.
/// </summary>
public sealed partial class ZLootProp : Component
{
	private static readonly List<ZLootProp> _all = new();
	private static Scene _registryScene;
	private static int _preloadedGen = -1;

	private static readonly string[] WoodCrateBreakSounds =
	[
		"physics/wood/wood_crate_break1.wav",
		"physics/wood/wood_crate_break2.wav",
		"physics/wood/wood_crate_break3.wav",
		"physics/wood/wood_crate_break4.wav",
		"physics/wood/wood_crate_break5.wav"
	];

	private static readonly string[] WoodFurnitureBreakSounds =
	[
		"physics/wood/wood_furniture_break1.wav",
		"physics/wood/wood_furniture_break2.wav"
	];

	private static readonly string[] CardboardBreakSounds =
	[
		"physics/cardboard/cardboard_box_break1.wav",
		"physics/cardboard/cardboard_box_break2.wav",
		"physics/cardboard/cardboard_box_break3.wav"
	];

	public static IReadOnlyList<ZLootProp> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZLootProp> GetAllInScene( Scene scene )
	{
		EnsureRegistryScene( scene );
		for ( int i = _all.Count - 1; i >= 0; i-- )
		{
			var p = _all[i];
			if ( !p.IsValid() || !p.Active || p.Scene != scene )
				_all.RemoveAt( i );
		}
		return _all;
	}

	private static void EnsureRegistryScene( Scene scene )
	{
		if ( !scene.IsValid() )
		{
			_all.Clear();
			_registryScene = null;
			return;
		}
		if ( _registryScene == scene ) return;
		_all.Clear();
		_registryScene = scene;
		foreach ( var p in scene.GetAllComponents<ZLootProp>() )
		{
			if ( p.IsValid() && p.Active )
				_all.Add( p );
		}
	}

	[Sync( SyncFlags.FromHost )] public int CatalogIndex { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] public int LootSize { get; set; } = 6;
	[Sync( SyncFlags.FromHost )] public string LootCategory { get; set; } = "all";
	[Sync( SyncFlags.FromHost )] public int SkinIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsMapProp { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsBroken { get; set; }
	[Sync( SyncFlags.FromHost )] public bool WasOpened { get; set; }
	[Sync( SyncFlags.FromHost )] public int PropMaterialKind { get; set; }
	[Sync( SyncFlags.FromHost )] public float PropMaxHealth { get; set; }

	private GameObject _visualGo;
	private ModelRenderer _visualMr;
	private BoxCollider _cachedBox;
	private ModelRenderer _cachedAnyMr;
	private int _appliedCatalogIndex = -999;
	private int _appliedSkin = -1;
	private int _appliedMountGen = -1;
	private bool _appliedBroken;

	protected override void OnAwake()
	{
		if ( Networking.IsHost )
			CaptureInitialState();
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsValid() )
		{
			EnsureRegistryScene( Scene );
			if ( !_all.Contains( this ) )
				_all.Add( this );
		}
	}

	protected override void OnDisabled()
	{
		_all.Remove( this );
	}

	protected override void OnStart()
	{
		EnsureSoundsPreloaded();
		if ( !IsMapProp ) EnsureVisuals();
		ApplyBrokenVisual( IsBroken );
	}

	protected override void OnDestroy()
	{
		_all.Remove( this );
		if ( _visualGo.IsValid() ) _visualGo.Destroy();
		_visualGo = null;
		_visualMr = null;
	}

	protected override void OnUpdate()
	{
		if ( _appliedBroken != IsBroken )
			ApplyBrokenVisual( IsBroken );

		if ( IsMapProp || Application.IsDedicatedServer ) return;

		bool needVisual = CatalogIndex >= 0 && (
			_appliedCatalogIndex != CatalogIndex
			|| _appliedSkin != SkinIndex
			|| _appliedMountGen != ZGModContent.IndexGeneration
			|| !_visualMr.IsValid() );

		if ( needVisual )
			EnsureVisuals();
	}

	public Vector3 GetCenter()
	{
		if ( !_cachedBox.IsValid() ) _cachedBox = GetComponent<BoxCollider>();
		if ( _cachedBox.IsValid() ) return WorldTransform.PointToWorld( _cachedBox.Center );
		if ( !_cachedAnyMr.IsValid() ) _cachedAnyMr = GetComponentInChildren<ModelRenderer>();
		if ( _cachedAnyMr.IsValid() && _cachedAnyMr.Model is not null )
			return _cachedAnyMr.WorldTransform.PointToWorld( _cachedAnyMr.Model.Bounds.Center );
		return WorldPosition + Vector3.Up * 16f;
	}

	private void ApplyBrokenVisual( bool broken )
	{
		_appliedBroken = broken;
		foreach ( var mr in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( mr.IsValid() ) mr.Enabled = !broken;
		}
		foreach ( var col in GetComponentsInChildren<Collider>( true ) )
		{
			if ( col.IsValid() ) col.Enabled = !broken;
		}
	}

	private void EnsureVisuals()
	{
		if ( Application.IsDedicatedServer || IsMapProp || CatalogIndex < 0 || !GameObject.IsValid() ) return;
		_appliedCatalogIndex = CatalogIndex;
		_appliedSkin = SkinIndex;
		_appliedMountGen = ZGModContent.IndexGeneration;

		var def = ZLootPropCatalog.GetByIndex( CatalogIndex );
		var sz = def.BoundsSize;
		var center = def.BoundsCenter;

		if ( !_visualGo.IsValid() )
		{
			var children = GameObject.Children;
			for ( int i = 0; i < children.Count; i++ )
			{
				var c = children[i];
				if ( c.IsValid() && c.Name == "VisualChild" )
				{
					_visualGo = c;
					_visualMr = c.GetComponent<ModelRenderer>();
					break;
				}
			}
		}

		if ( !_visualGo.IsValid() )
		{
			_visualGo = new GameObject( true, "VisualChild" )
			{
				Parent = GameObject,
				NetworkMode = NetworkMode.Never,
				LocalPosition = Vector3.Zero,
				LocalRotation = Rotation.Identity,
				LocalScale = Vector3.One
			};
			_visualGo.Tags.Add( "lootprop" );
			_visualMr = _visualGo.AddComponent<ModelRenderer>();
		}

		if ( !_visualMr.IsValid() ) return;

		string resolved = ZGModContent.ResolvePath( def.VmdlPath );
		Model mdl = null;
		bool usingAuthentic = false;

		if ( !string.IsNullOrEmpty( resolved ) )
		{
			var loaded = ZGModContent.GetModelOrFallback( resolved, null, null, out bool isMounted );
			if ( isMounted && loaded is not null && !loaded.IsError && loaded.MeshCount > 0 )
			{
				mdl = loaded;
				usingAuthentic = true;
			}
		}

		if ( usingAuthentic )
		{
			_visualMr.Model = mdl;
			_visualMr.Tint = Color.White;
			_visualMr.RenderType = ModelRenderer.ShadowRenderType.On;
			if ( SkinIndex > 0 && mdl.MaterialGroupCount > SkinIndex )
				_visualMr.MaterialGroup = $"Skin {SkinIndex}";
			else
				_visualMr.MaterialGroup = "default";
			_visualGo.LocalScale = Vector3.One;
			_visualGo.LocalRotation = Rotation.Identity;
			_visualGo.LocalPosition = -center;
		}
		else
		{
			// Graceful fallback scaled cleanly to exact catalog bounds until assets compile into .vmdl_c
			string fallbackPath = def.MaterialKind switch
			{
				ZLootPropMaterialKind.Cardboard => ZModels.CardboardBox,
				ZLootPropMaterialKind.WoodCrate or ZLootPropMaterialKind.WoodFurniture => ZModels.WoodenCrate,
				ZLootPropMaterialKind.Plastic or ZLootPropMaterialKind.Metal when def.ShortName.Contains( "barrel" ) || def.ShortName.Contains( "drum" ) => ZModels.OilDrum,
				_ => ZModels.Box
			};
			var fb = Model.Load( fallbackPath ) ?? Model.Load( ZModels.Box );
			if ( fb is null ) return;
			_visualMr.Model = fb;
			_visualMr.Tint = def.MaterialKind switch
			{
				ZLootPropMaterialKind.Cardboard => new Color( 0.72f, 0.56f, 0.38f ),
				ZLootPropMaterialKind.WoodFurniture => new Color( 0.54f, 0.38f, 0.24f ),
				ZLootPropMaterialKind.Plastic => new Color( 0.22f, 0.42f, 0.72f ),
				ZLootPropMaterialKind.Metal => new Color( 0.48f, 0.50f, 0.53f ),
				_ => Color.White
			};
			var fbSize = fb.Bounds.Size;
			var scale = new Vector3(
				sz.x / MathF.Max( fbSize.x, 1f ),
				sz.y / MathF.Max( fbSize.y, 1f ),
				sz.z / MathF.Max( fbSize.z, 1f ) );
			_visualGo.LocalScale = scale;
			_visualGo.LocalRotation = Rotation.Identity;
			_visualGo.LocalPosition = -fb.Bounds.Center * scale;
		}
	}

	private static void EnsureSoundsPreloaded()
	{
		if ( Application.IsDedicatedServer || !ZGModContent.IsInitialized ) return;
		int gen = ZGModContent.IndexGeneration;
		if ( gen <= 0 || _preloadedGen == gen ) return;
		_preloadedGen = gen;

		foreach ( var s in WoodCrateBreakSounds ) PreloadDual( s );
		foreach ( var s in WoodFurnitureBreakSounds ) PreloadDual( s );
		foreach ( var s in CardboardBreakSounds ) PreloadDual( s );
	}

	private static void PreloadDual( string relPath )
	{
		ZGModContent.PreloadSound( $"mount://hl2/sound/{relPath}.vsnd" );
		ZGModContent.PreloadSound( $"mount://gmod/sound/{relPath}.vsnd" );
	}

	private static bool TryPlayRandomSourceSound( string[] relPaths, Vector3 pos, float vol, float pitch, float dist = 1600f )
	{
		if ( relPaths is null || relPaths.Length == 0 ) return false;
		var rel = Game.Random.FromArray( relPaths );
		return ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{rel}.vsnd", pos, vol, pitch, dist )
			|| ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/{rel}.vsnd", pos, vol, pitch, dist );
	}

	[Rpc.Broadcast]
	private void BroadcastBrokenVisualRpc( bool broken ) => ApplyBrokenVisual( broken );

	[Rpc.Broadcast]
	private void BroadcastBreakFxRpc( Vector3 pos, int materialKind )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		EnsureSoundsPreloaded();
		var kind = (ZLootPropMaterialKind)materialKind;
		bool played = kind switch
		{
			ZLootPropMaterialKind.Cardboard => TryPlayRandomSourceSound( CardboardBreakSounds, pos, 0.90f, Game.Random.Float( 0.92f, 1.08f ) ),
			ZLootPropMaterialKind.WoodFurniture => TryPlayRandomSourceSound( WoodFurnitureBreakSounds, pos, 0.92f, Game.Random.Float( 0.92f, 1.08f ) ),
			_ => TryPlayRandomSourceSound( WoodCrateBreakSounds, pos, 0.92f, Game.Random.Float( 0.92f, 1.08f ) )
		};
		if ( !played )
			ZMath.PlaySound3D( ZSounds.ImpactWood, pos, 0.90f, Game.Random.Float( 0.88f, 1.06f ) );

		string fx = kind == ZLootPropMaterialKind.Cardboard ? ZModels.FxHitCardboard : ZModels.FxHitWood;
		ZBloodSystem.SpawnPrefabFx( Scene, fx, pos, Rotation.Identity, 1.6f, 1.15f );
	}
}

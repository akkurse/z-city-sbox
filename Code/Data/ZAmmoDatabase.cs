namespace ZCity;

public sealed class ZAmmoDef
{
	public string Key { get; init; }
	public string Name { get; init; }
	public int MaxCarry { get; init; }
	public float Damage { get; init; }
	public float Force { get; init; }
	public float Penetration { get; init; }
	public float SpeedMeters { get; init; }
	public float DiameterMm { get; init; }
	public float MassGrams { get; init; }
	public int NumPellets { get; init; }
	public float AirResistMul { get; init; }
	public float PelletSpread { get; init; }
	public bool IsBuckshot { get; init; }
	public bool IsRubber { get; init; }
	public bool IsTranquilizer { get; init; }
	public bool IsSubsonic { get; init; }
	public bool IsExplosive { get; init; }
	public bool IsBlank { get; init; }
	public float MaxDistance { get; init; }
	public bool NoRicochet { get; init; }
	public float PhysPenetrationMul { get; init; } = 1f;
}

/// <summary>
/// Full Z-City caliber table extracted directly from lua/homigrad/sh_ammostuff.lua.
/// </summary>
public static class ZAmmoDatabase
{
	[SkipHotload] private static Dictionary<string, ZAmmoDef> _byName;
	[SkipHotload] private static List<ZAmmoDef> _all;
	public static Dictionary<string, ZAmmoDef> ByName { get { EnsureInit(); return _byName; } }
	public static List<ZAmmoDef> All { get { EnsureInit(); return _all; } }

	public static ZAmmoDef Default { get; } = new()
	{
		Key = "9x19mm", Name = "9x19 mm Parabellum", MaxCarry = 120,
		Damage = 28f, Force = 22f, Penetration = 6f, SpeedMeters = 380f,
		DiameterMm = 9f, MassGrams = 8f, NumPellets = 1, AirResistMul = 0.0001f
	};

	private static void EnsureInit()
	{
		if ( _byName is not null ) return;
		var byName = new Dictionary<string, ZAmmoDef>( StringComparer.OrdinalIgnoreCase );
		var all = new List<ZAmmoDef>();
		void Add( ZAmmoDef def )
		{
			if ( byName.ContainsKey( def.Name ) ) return;
			all.Add( def );
			byName[def.Name] = def;
			byName.TryAdd( def.Key, def );
			byName.TryAdd( def.Name.Replace( " ", "" ), def );
		}
		Add( new ZAmmoDef { Key = "5.56x45mm", Name = "5.56x45 mm", MaxCarry = 120, Damage = 49f, Force = 44f, Penetration = 9.2f, SpeedMeters = 980f, DiameterMm = 5.56f, MassGrams = 3.56f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.56x45mmm855", Name = "5.56x45 mm M855", MaxCarry = 120, Damage = 38f, Force = 44f, Penetration = 13.5f, SpeedMeters = 920f, DiameterMm = 5.56f, MassGrams = 4f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.56x45mmm855a1", Name = "5.56x45 mm M855A1", MaxCarry = 120, Damage = 34f, Force = 44f, Penetration = 20.4f, SpeedMeters = 940f, DiameterMm = 5.56f, MassGrams = 4f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.56x45mmm995", Name = "5.56x45 mm M995", MaxCarry = 120, Damage = 29f, Force = 29f, Penetration = 21.9f, SpeedMeters = 1030f, DiameterMm = 5.56f, MassGrams = 3.4f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x39mmsp", Name = "7.62x39 mm SP", MaxCarry = 120, Damage = 57f, Force = 45f, Penetration = 8.2f, SpeedMeters = 715f, DiameterMm = 7.62f, MassGrams = 8.1f, NumPellets = 1, AirResistMul = 0.00011f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x39mm", Name = "7.62x39 mm", MaxCarry = 120, Damage = 48f, Force = 50f, Penetration = 12.9f, SpeedMeters = 715f, DiameterMm = 7.62f, MassGrams = 7.9f, NumPellets = 1, AirResistMul = 0.00011f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x39mmbp", Name = "7.62x39 mm BP gzh", MaxCarry = 120, Damage = 47f, Force = 66f, Penetration = 18.2f, SpeedMeters = 720f, DiameterMm = 7.62f, MassGrams = 7.9f, NumPellets = 1, AirResistMul = 0.00011f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".366tkmfmj", Name = ".366 TKM", MaxCarry = 120, Damage = 50f, Force = 50f, Penetration = 11.5f, SpeedMeters = 650f, DiameterMm = 9.58f, MassGrams = 13.5f, NumPellets = 1, AirResistMul = 0.00011f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".366tkmgeksa", Name = ".366 TKM 'Geksa'", MaxCarry = 120, Damage = 84f, Force = 50f, Penetration = 7.9f, SpeedMeters = 550f, DiameterMm = 9.58f, MassGrams = 15.5f, NumPellets = 1, AirResistMul = 0.00011f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.45x39mm", Name = "5.45x39 mm", MaxCarry = 120, Damage = 37f, Force = 35f, Penetration = 10.2f, SpeedMeters = 890f, DiameterMm = 5.45f, MassGrams = 3.4f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.45x39mm7n22", Name = "5.45x39 mm BP 7N22", MaxCarry = 120, Damage = 33f, Force = 33f, Penetration = 17.8f, SpeedMeters = 890f, DiameterMm = 5.45f, MassGrams = 3.4f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.45x39mm7n39", Name = "5.45x39 mm PPBS 7N39", MaxCarry = 120, Damage = 26f, Force = 26f, Penetration = 21.9f, SpeedMeters = 850f, DiameterMm = 5.45f, MassGrams = 4.1f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "metal_debris", Name = "Metal Debris", MaxCarry = 46, Damage = 16f, Force = 12f, Penetration = 8f, SpeedMeters = 700f, DiameterMm = 12f, MassGrams = 4f, NumPellets = 8, AirResistMul = 0.001f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false, PhysPenetrationMul = 65f } );
		Add( new ZAmmoDef { Key = "12/70gauge", Name = "12/70 gauge", MaxCarry = 46, Damage = 16f, Force = 8f, Penetration = 7.5f, SpeedMeters = 400f, DiameterMm = 1.5f, MassGrams = 4f, NumPellets = 8, AirResistMul = 0.0003f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "12/70beanbag", Name = "12/70 beanbag", MaxCarry = 46, Damage = 60f, Force = 150f, Penetration = 1.1f, SpeedMeters = 90f, DiameterMm = 12f, MassGrams = 40f, NumPellets = 1, AirResistMul = 0.0003f, PelletSpread = 0f, IsBuckshot = false, IsRubber = true, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "12/70slug", Name = "12/70 Slug", MaxCarry = 46, Damage = 115f, Force = 120f, Penetration = 10.1f, SpeedMeters = 430f, DiameterMm = 12f, MassGrams = 32f, NumPellets = 1, AirResistMul = 0.00015f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "12/70rip", Name = "12/70 RIP", MaxCarry = 46, Damage = 200f, Force = 90f, Penetration = 7.2f, SpeedMeters = 380f, DiameterMm = 12f, MassGrams = 20f, NumPellets = 1, AirResistMul = 0.00015f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "12/70blank", Name = "12/70 Blank", MaxCarry = 46, Damage = 16f, Force = 8f, Penetration = 1f, SpeedMeters = 400f, DiameterMm = 1.5f, MassGrams = 4f, NumPellets = 8, AirResistMul = 0.0003f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false, IsBlank = true } );
		Add( new ZAmmoDef { Key = "23x75sh10", Name = "23x75 SH10", MaxCarry = 46, Damage = 20f, Force = 6f, Penetration = 8.1f, SpeedMeters = 360f, DiameterMm = 2.3f, MassGrams = 4.5f, NumPellets = 10, AirResistMul = 0.0007f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "23x75sh25", Name = "23x75 SH25", MaxCarry = 46, Damage = 20f, Force = 2f, Penetration = 7.5f, SpeedMeters = 360f, DiameterMm = 0.92f, MassGrams = 1.28f, NumPellets = 25, AirResistMul = 0.0007f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "23x75barricade", Name = "23x75 Barricade", MaxCarry = 46, Damage = 150f, Force = 100f, Penetration = 12.4f, SpeedMeters = 400f, DiameterMm = 23f, MassGrams = 55f, NumPellets = 1, AirResistMul = 0.0009f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "23x75zvezda", Name = "23x75 Zvezda", MaxCarry = 46, Damage = 1f, Force = 1f, Penetration = 1f, SpeedMeters = 80f, DiameterMm = 1.5f, MassGrams = 60f, NumPellets = 1, AirResistMul = 0.0003f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false, MaxDistance = 32f } );
		Add( new ZAmmoDef { Key = "23x75waver", Name = "23x75 Wave R", MaxCarry = 46, Damage = 80f, Force = 100f, Penetration = 2.2f, SpeedMeters = 120f, DiameterMm = 23f, MassGrams = 15f, NumPellets = 1, AirResistMul = 0.0008f, PelletSpread = 0f, IsBuckshot = false, IsRubber = true, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "20/70gauge", Name = "20/70 gauge", MaxCarry = 50, Damage = 12f, Force = 6f, Penetration = 7.6f, SpeedMeters = 410f, DiameterMm = 3.333f, MassGrams = 4f, NumPellets = 11, AirResistMul = 0.00025f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "20/70slug", Name = "20/70 Slug", MaxCarry = 50, Damage = 120f, Force = 120f, Penetration = 9.8f, SpeedMeters = 450f, DiameterMm = 20f, MassGrams = 24f, NumPellets = 1, AirResistMul = 0.00025f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "20/70flechette", Name = "20/70 Flechette", MaxCarry = 50, Damage = 16f, Force = 6f, Penetration = 6.1f, SpeedMeters = 400f, DiameterMm = 3.333f, MassGrams = 1.667f, NumPellets = 8, AirResistMul = 0.00025f, PelletSpread = 0f, IsBuckshot = true, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x18mm", Name = "9x18 mm", MaxCarry = 80, Damage = 23f, Force = 24f, Penetration = 7.9f, SpeedMeters = 315f, DiameterMm = 9f, MassGrams = 6.1f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x18mmpbm", Name = "9x18 mm PBM", MaxCarry = 80, Damage = 23f, Force = 24f, Penetration = 8.1f, SpeedMeters = 485f, DiameterMm = 9f, MassGrams = 3.7f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x17mm", Name = "9x17 mm", MaxCarry = 80, Damage = 24f, Force = 24f, Penetration = 3.1f, SpeedMeters = 290f, DiameterMm = 9f, MassGrams = 4.8f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x19mmparabellum", Name = "9x19 mm Parabellum", MaxCarry = 80, Damage = 25f, Force = 25f, Penetration = 3.8f, SpeedMeters = 365f, DiameterMm = 9f, MassGrams = 7.5f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x19mmpbp", Name = "9x19 mm PBP gzh", MaxCarry = 80, Damage = 22f, Force = 22f, Penetration = 11.8f, SpeedMeters = 535f, DiameterMm = 9f, MassGrams = 4.1f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x19mmqm", Name = "9x19 mm QuakeMaker", MaxCarry = 80, Damage = 48f, Force = 27f, Penetration = 3.6f, SpeedMeters = 340f, DiameterMm = 9f, MassGrams = 6.5f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.65x17mm", Name = "7.65x17 mm", MaxCarry = 80, Damage = 21f, Force = 25f, Penetration = 3.2f, SpeedMeters = 310f, DiameterMm = 9f, MassGrams = 4.8f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".40sw", Name = ".40 SW", MaxCarry = 80, Damage = 28f, Force = 45f, Penetration = 4.3f, SpeedMeters = 350f, DiameterMm = 11.18f, MassGrams = 10.7f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".45acp", Name = ".45 ACP", MaxCarry = 80, Damage = 30f, Force = 35f, Penetration = 3.9f, SpeedMeters = 260f, DiameterMm = 11.19f, MassGrams = 14.9f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".45acpp", Name = ".45 ACP +P", MaxCarry = 80, Damage = 30f, Force = 35f, Penetration = 7.8f, SpeedMeters = 330f, DiameterMm = 11.19f, MassGrams = 12.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".45acphydroshock", Name = ".45 ACP Hydro Shock", MaxCarry = 80, Damage = 52f, Force = 50f, Penetration = 3.3f, SpeedMeters = 280f, DiameterMm = 11.19f, MassGrams = 14.9f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x25mm", Name = "7.62x25 mm", MaxCarry = 100, Damage = 35f, Force = 35f, Penetration = 9f, SpeedMeters = 376f, DiameterMm = 10f, MassGrams = 10f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x19mmgreentracer", Name = "9x19 mm Green Tracer", MaxCarry = 80, Damage = 25f, Force = 25f, Penetration = 3.7f, SpeedMeters = 340f, DiameterMm = 9f, MassGrams = 7.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".45rubber", Name = ".45 Rubber", MaxCarry = 80, Damage = 30f, Force = 30f, Penetration = 0.8f, SpeedMeters = 260f, DiameterMm = 11.19f, MassGrams = 1.5f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = true, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9mmpakblank", Name = "9mm PAK Blank", MaxCarry = 80, Damage = 8f, Force = 5f, Penetration = 0.5f, SpeedMeters = 259f, DiameterMm = 11.19f, MassGrams = 10f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false, MaxDistance = 32f } );
		Add( new ZAmmoDef { Key = "9mmpakflashdefense", Name = "9mm PAK Flash Defense", MaxCarry = 80, Damage = 5f, Force = 5f, Penetration = 0.5f, SpeedMeters = 259f, DiameterMm = 11.19f, MassGrams = 10f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false, MaxDistance = 32f } );
		Add( new ZAmmoDef { Key = "18x45mmtraumatic", Name = "18x45mm Traumatic", MaxCarry = 80, Damage = 35f, Force = 32f, Penetration = 2.3f, SpeedMeters = 124f, DiameterMm = 18f, MassGrams = 11.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = true, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "18x45mmflashdefense", Name = "18x45mm Flash Defense", MaxCarry = 80, Damage = 15f, Force = 10f, Penetration = 1f, SpeedMeters = 250f, DiameterMm = 18f, MassGrams = 18f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false, MaxDistance = 32f } );
		Add( new ZAmmoDef { Key = "4.6x30mm", Name = "4.6x30 mm", MaxCarry = 120, Damage = 23f, Force = 23f, Penetration = 8.7f, SpeedMeters = 620f, DiameterMm = 4.6f, MassGrams = 2.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "4.6x30mmap", Name = "4.6x30 mm AP SX", MaxCarry = 120, Damage = 22f, Force = 22f, Penetration = 11.8f, SpeedMeters = 675f, DiameterMm = 4.6f, MassGrams = 2f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.7x28mm", Name = "5.7x28 mm", MaxCarry = 150, Damage = 26f, Force = 26f, Penetration = 9.1f, SpeedMeters = 792f, DiameterMm = 5.7f, MassGrams = 1.8f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "5.7x28mmap", Name = "5.7x28 mm SS190", MaxCarry = 150, Damage = 23f, Force = 23f, Penetration = 11.7f, SpeedMeters = 716f, DiameterMm = 5.7f, MassGrams = 2f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".44remingtonmagnum", Name = ".44 Remington Magnum", MaxCarry = 150, Damage = 40f, Force = 40f, Penetration = 9.5f, SpeedMeters = 450f, DiameterMm = 10.9f, MassGrams = 15.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".357magnum", Name = ".357 Magnum", MaxCarry = 150, Damage = 40f, Force = 40f, Penetration = 5.8f, SpeedMeters = 440f, DiameterMm = 9f, MassGrams = 10.2f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".38special", Name = ".38 Special", MaxCarry = 150, Damage = 27f, Force = 27f, Penetration = 3.5f, SpeedMeters = 290f, DiameterMm = 9.1f, MassGrams = 10.2f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "14.5x114mmb32", Name = "14.5x114mm B32", MaxCarry = 10, Damage = 550f, Force = 100f, Penetration = 270.2f, SpeedMeters = 1000f, DiameterMm = 14.5f, MassGrams = 64f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "14.5x114mmbztm", Name = "14.5x114mm BZTM", MaxCarry = 120, Damage = 550f, Force = 100f, Penetration = 270.2f, SpeedMeters = 1000f, DiameterMm = 14.5f, MassGrams = 64f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x39mm", Name = "9x39 mm", MaxCarry = 150, Damage = 52f, Force = 42f, Penetration = 10.9f, SpeedMeters = 290f, DiameterMm = 9f, MassGrams = 16f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "9x39mmsp6", Name = "9x39 mm SP-6", MaxCarry = 150, Damage = 50f, Force = 42f, Penetration = 16.8f, SpeedMeters = 290f, DiameterMm = 9f, MassGrams = 16f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".50actionexpress", Name = ".50 Action Express", MaxCarry = 150, Damage = 52f, Force = 40f, Penetration = 9.2f, SpeedMeters = 450f, DiameterMm = 12.7f, MassGrams = 21f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".50actionexpresscopper", Name = ".50 Action Express Copper Solid", MaxCarry = 150, Damage = 65f, Force = 40f, Penetration = 11.2f, SpeedMeters = 470f, DiameterMm = 12.7f, MassGrams = 20f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".50actionexpressjhp", Name = ".50 Action Express JHP", MaxCarry = 150, Damage = 95f, Force = 110f, Penetration = 5.4f, SpeedMeters = 440f, DiameterMm = 12.7f, MassGrams = 19.4f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x51mm", Name = "7.62x51 mm", MaxCarry = 120, Damage = 65f, Force = 65f, Penetration = 14.1f, SpeedMeters = 850f, DiameterMm = 7.62f, MassGrams = 9.5f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x51mmm993", Name = "7.62x51 mm M993", MaxCarry = 120, Damage = 74.7f, Force = 69f, Penetration = 22.4f, SpeedMeters = 910f, DiameterMm = 7.62f, MassGrams = 8.2f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x54mm", Name = "7.62x54 mm", MaxCarry = 120, Damage = 70f, Force = 70f, Penetration = 12.3f, SpeedMeters = 830f, DiameterMm = 7.62f, MassGrams = 9.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "7.62x54mm7n26", Name = "7.62x54 mm 7N26", MaxCarry = 120, Damage = 68f, Force = 68f, Penetration = 19.3f, SpeedMeters = 825f, DiameterMm = 7.62f, MassGrams = 9.9f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".338lapuamagnum", Name = ".338 Lapua Magnum", MaxCarry = 120, Damage = 180f, Force = 60f, Penetration = 32.2f, SpeedMeters = 910f, DiameterMm = 8.6f, MassGrams = 16.2f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = ".22longrifle", Name = ".22 Long Rifle", MaxCarry = 120, Damage = 16f, Force = 20f, Penetration = 2.4f, SpeedMeters = 330f, DiameterMm = 5.72f, MassGrams = 2.6f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "12.7x108mm", Name = "12.7x108 mm", MaxCarry = 120, Damage = 150f, Force = 40f, Penetration = 60.4f, SpeedMeters = 820f, DiameterMm = 12.7f, MassGrams = 48f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "12.7x55mm", Name = "12.7x55 mm", MaxCarry = 120, Damage = 255f, Force = 40f, Penetration = 21.5f, SpeedMeters = 295f, DiameterMm = 12.7f, MassGrams = 48f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "armature", Name = "Armature", MaxCarry = 90, Damage = 256.8f, Force = 30.9f, Penetration = 50f, SpeedMeters = 400f, DiameterMm = 7.62f, MassGrams = 200f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "arrow", Name = "Arrow", MaxCarry = 40, Damage = 35f, Force = 30f, Penetration = 11f, SpeedMeters = 90f, DiameterMm = 7.62f, MassGrams = 40f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false, PhysPenetrationMul = 0f } );
		Add( new ZAmmoDef { Key = "grenade_30x29mm", Name = "Grenade 30x29mm", MaxCarry = 120, Damage = 0f, Force = 0f, Penetration = 0f, SpeedMeters = 55f, DiameterMm = 7.62f, MassGrams = 200f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = true, PhysPenetrationMul = 0f } );
		Add( new ZAmmoDef { Key = "rpg-7projectile", Name = "RPG-7 Projectile", MaxCarry = 120, Damage = 180f, Force = 5000f, Penetration = 40f, SpeedMeters = 120f, DiameterMm = 85f, MassGrams = 2200f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = true } );
		Add( new ZAmmoDef { Key = "tasercartridge", Name = "Taser Cartridge", MaxCarry = 120, Damage = 8f, Force = 12f, Penetration = 1f, SpeedMeters = 55f, DiameterMm = 6f, MassGrams = 10f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "pulse", Name = "Pulse", MaxCarry = 120, Damage = 58f, Force = 50f, Penetration = 23.6f, SpeedMeters = 1000f, DiameterMm = 10f, MassGrams = 10f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false, NoRicochet = true } );
		Add( new ZAmmoDef { Key = "blood", Name = "Blood", MaxCarry = 120, Damage = 0f, Force = 50f, Penetration = 17f, SpeedMeters = 1000f, DiameterMm = 10f, MassGrams = 10f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = false, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "20mm", Name = "20mm", MaxCarry = 20, Damage = 100f, Force = 120f, Penetration = 1f, SpeedMeters = 170f, DiameterMm = 20f, MassGrams = 50f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "tranquilizerdarts", Name = "Tranquilizer Darts", MaxCarry = 30, Damage = 5f, Force = 10f, Penetration = 0f, SpeedMeters = 650f, DiameterMm = 9f, MassGrams = 18f, NumPellets = 1, AirResistMul = 0.0002f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = true, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "nails", Name = "Nails", MaxCarry = 120, Damage = 0f, Force = 50f, Penetration = 0f, SpeedMeters = 0f, DiameterMm = 0f, MassGrams = 0f, NumPellets = 1, AirResistMul = 0.0001f, PelletSpread = 0f, IsBuckshot = false, IsRubber = false, IsTranquilizer = false, IsSubsonic = true, IsExplosive = false } );
		Add( new ZAmmoDef { Key = "shrapnel", Name = "Shrapnel", MaxCarry = 0, Damage = 36f, Force = 14f, Penetration = 6.5f, SpeedMeters = 620f, DiameterMm = 4f, MassGrams = 2.5f, NumPellets = 1, AirResistMul = 0.0012f } );
		byName.TryAdd( "tranq", byName["Tranquilizer Darts"] );
		byName.TryAdd( "RPG_Round", byName["RPG-7 Projectile"] );
		_all = all;
		_byName = byName;
	}

	public static ZAmmoDef Get( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return Default;
		if ( ByName.TryGetValue( name, out var d ) ) return d;
		var compact = name.Replace( " ", "" );
		if ( ByName.TryGetValue( compact, out d ) ) return d;
		foreach ( var kv in ByName )
			if ( kv.Key.Contains( name, StringComparison.OrdinalIgnoreCase ) ) return kv.Value;
		return Default;
	}
}

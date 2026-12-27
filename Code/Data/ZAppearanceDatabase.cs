namespace ZCity;

public sealed class ZOutfitPreset
{
	public string Id { get; init; }
	public string Name { get; init; }
	public string[] ClothingPaths { get; init; }
	public Color BodyTint { get; init; } = Color.White;
}

public sealed class ZAppearanceSaveData
{
	public string CitizenModelKey { get; set; } = "Male 07";
	public string JacketKey { get; set; } = "normal";
	public string PantsKey { get; set; } = "normal";
	public string BootsKey { get; set; } = "normal";
	public int FacemapIndex { get; set; }
	public int GloveIndex { get; set; }
	public string HatAccessory { get; set; } = "";
	public string FaceAccessory { get; set; } = "";
	public string BodyAccessory { get; set; } = "";
	public string RpName { get; set; } = "John Z-City";
	public float ColorR { get; set; } = 0.72f;
	public float ColorG { get; set; } = 0.12f;
	public float ColorB { get; set; } = 0.12f;
}

public sealed class ZExperienceSaveData
{
	public int Experience { get; set; }
	public float Skill { get; set; }
	public int Kills { get; set; }
	public int Deaths { get; set; }
	public int Suicides { get; set; }
}

public static class ZAppearanceDatabase
{
	private const string AppearanceFile = "zcity/appearance.json";
	private const string ExperienceFile = "zcity/experience.json";

	public static ZAppearanceSaveData LoadLocalAppearance()
	{
		try
		{
			if ( FileSystem.Data.FileExists( AppearanceFile ) )
				return FileSystem.Data.ReadJson<ZAppearanceSaveData>( AppearanceFile ) ?? new();
		}
		catch { }
		return new();
	}

	public static void SaveLocalAppearance( ZAppearanceSaveData data )
	{
		if ( data is null ) return;
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteJson( AppearanceFile, data );
		}
		catch { }
	}

	public static ZExperienceSaveData LoadLocalExperience()
	{
		try
		{
			if ( FileSystem.Data.FileExists( ExperienceFile ) )
				return FileSystem.Data.ReadJson<ZExperienceSaveData>( ExperienceFile ) ?? new();
		}
		catch { }
		return new();
	}

	public static void SaveLocalExperience( ZExperienceSaveData data )
	{
		if ( data is null ) return;
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteJson( ExperienceFile, data );
		}
		catch { }
	}

	public static readonly string[] MaleFirstNames =
	[
		"Mike", "Dave", "Michel", "John", "Fred", "Michiel", "Steven", "Sergio",
		"Joel", "Samuel", "Larry", "Sean", "Thomas", "Jose", "Bobby", "Richard", "David"
	];

	public static readonly string[] FemaleFirstNames =
	[
		"Denise", "Joyce", "Jane", "Sara", "Emily", "Charlotte", "Cathy", "Ruth",
		"Julia", "Tanya", "Wanda", "Elizabeth", "Nicole", "Stacey", "Mary", "Anna", "Diana"
	];

	public static readonly string[] FirstNames =
	[
		"Alex", "Dmitry", "Viktor", "Sergey", "Ivan", "Nikolai", "Max", "David",
		"John", "Michael", "Daniel", "Thomas", "Arthur", "Marcus", "Lucas", "Roman",
		"Elena", "Anna", "Maria", "Katya", "Olga", "Sarah", "Claire", "Nina",
		"Oleg", "Anton", "Pavel", "Andrey", "Boris", "Kirill", "Denis", "Egor"
	];

	public static readonly string[] LastNames =
	[
		"Volkov", "Sokolov", "Morozov", "Petrov", "Kuznetsov", "Popov", "Orlov", "Vasiliev",
		"Miller", "Mercer", "Kowalski", "Novak", "Reyes", "Carter", "Brooks", "Vance",
		"Freeman", "Calhoun", "Grayson", "Kravchenko", "Belov", "Lebedev", "Tarasov", "Zaitsev"
	];

	public static readonly ZOutfitPreset[] CivilianOutfits =
	[
		new() { Id = "civ_hoodie", Name = "Street Hoodie", ClothingPaths = [ "models/citizen_clothes/jacket/hoodie/hoodie.clothing", "models/citizen_clothes/trousers/jeans/jeans.clothing", "models/citizen_clothes/shoes/sneakers/sneakers.clothing" ] },
		new() { Id = "civ_flannel", Name = "Flannel & Jeans", ClothingPaths = [ "models/citizen_clothes/shirt/flannel_shirt/flannel_shirt.clothing", "models/citizen_clothes/trousers/jeans/jeans_black.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "civ_bomber", Name = "Bomber Jacket", ClothingPaths = [ "models/citizen_clothes/jacket/bomber_jacket/bomber_jacket.clothing", "models/citizen_clothes/trousers/cargopants/brown_cargo_pants.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "civ_leather", Name = "Leather Jacket", ClothingPaths = [ "models/citizen_clothes/jacket/brown_leather_jacket/brown_leather_jacket.clothing", "models/citizen_clothes/trousers/jeans/jeans.clothing", "models/citizen_clothes/shoes/trainers/trainers.clothing" ] },
		new() { Id = "civ_suit", Name = "Office Suit", ClothingPaths = [ "models/citizen_clothes/shirt/waistcoat_and_shirt/waistcoat_and_shirt.clothing", "models/citizen_clothes/trousers/smarttrousers/trousers.smart.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "civ_polo", Name = "Casual Polo", ClothingPaths = [ "models/citizen_clothes/shirt/polo_shirt/polo_shirt.clothing", "models/citizen_clothes/trousers/loosejeans/loose_jeans.clothing", "models/citizen_clothes/shoes/sneakers/blue_sneakers.clothing" ] },
		new() { Id = "civ_track", Name = "Tracksuit", ClothingPaths = [ "models/citizen_clothes/jacket/wind_breaker/wind_breaker.clothing", "models/citizen_clothes/trousers/trackiebottoms/trackie_bottoms_black.clothing", "models/citizen_clothes/shoes/sneakers/sneakers.clothing" ] },
		new() { Id = "civ_winter", Name = "Winter Coat", ClothingPaths = [ "models/citizen_clothes/jacket/winter_coat/winter_coat.clothing", "models/citizen_clothes/trousers/jeans/jeans_black.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] }
	];

	public static readonly ZOutfitPreset[] ClassOutfits =
	[
		new() { Id = "cls_police", Name = "Police", ClothingPaths = [ "models/citizen_clothes/hat/police_hat/police_hat.clothing", "models/citizen_clothes/shirt/polo_shirt/polo_shirt.clothing", "models/citizen_clothes/trousers/smarttrousers/trousers.smart.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ], BodyTint = new Color( 0.85f, 0.9f, 1f ) },
		new() { Id = "cls_swat", Name = "SWAT", ClothingPaths = [ "models/citizen_clothes/jacket/biker_jacket/biker_jacket.clothing", "models/citizen_clothes/trousers/jeans/jeans_black.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "cls_ng", Name = "National Guard", ClothingPaths = [ "models/citizen_clothes/shirt/army_shirt/army_shirt.clothing", "models/citizen_clothes/trousers/cargopants/cargo_pants_army.clothing", "models/citizen_clothes/shoes/boots/army_boots.clothing" ] },
		new() { Id = "cls_terrorist", Name = "Terrorist", ClothingPaths = [ "models/citizen_clothes/jacket/bomber_jacket/bomber_jacket.clothing", "models/citizen_clothes/trousers/cargopants/brown_cargo_pants.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "cls_rebel", Name = "Rebel", ClothingPaths = [ "models/citizen_clothes/jacket/puffer_jacket/puffer_jacket.clothing", "models/citizen_clothes/trousers/cargopants/brown_cargo_pants.clothing", "models/citizen_clothes/shoes/boots/army_boots.clothing" ] },
		new() { Id = "cls_combine", Name = "Combine", ClothingPaths = [ "models/citizen_clothes/hat/scifi_trooper_helmet/scifi_trooper_helmet.clothing", "models/citizen_clothes/jacket/biker_jacket/biker_jacket.clothing", "models/citizen_clothes/trousers/jeans/jeans_black.clothing", "models/citizen_clothes/shoes/boots/army_boots.clothing" ], BodyTint = new Color( 0.72f, 0.8f, 0.92f ) },
		new() { Id = "cls_doctor", Name = "Doctor", ClothingPaths = [ "models/citizen_clothes/jacket/labcoat/labcoat.clothing", "models/citizen_clothes/trousers/smarttrousers/trousers.smart.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "cls_bloodz", Name = "Bloodz", ClothingPaths = [ "models/citizen_clothes/jacket/hoodie/hoodie.clothing", "models/citizen_clothes/trousers/jeans/jeans_black.clothing", "models/citizen_clothes/shoes/sneakers/sneakers.clothing" ], BodyTint = new Color( 1f, 0.65f, 0.65f ) },
		new() { Id = "cls_groove", Name = "Grove Street", ClothingPaths = [ "models/citizen_clothes/jacket/hoodie/hoodie.clothing", "models/citizen_clothes/trousers/cargopants/cargo_pants_army.clothing", "models/citizen_clothes/shoes/sneakers/sneakers.clothing" ], BodyTint = new Color( 0.68f, 1f, 0.68f ) },
		new() { Id = "cls_zombie", Name = "Infected", ClothingPaths = [ "models/citizen_clothes/shirt/jumpsuit/prison_jumpsuit.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ], BodyTint = new Color( 0.65f, 0.78f, 0.56f ) },
		new() { Id = "cls_cowboy", Name = "Wild West", ClothingPaths = [ "models/citizen_clothes/hat/cowboy_hat/cowboy_hat.clothing", "models/citizen_clothes/jacket/brown_leather_jacket/brown_leather_jacket.clothing", "models/citizen_clothes/trousers/jeans/jeans.clothing", "models/citizen_clothes/shoes/boots/black_boots.clothing" ] },
		new() { Id = "cls_chef", Name = "Cook", ClothingPaths = [ "models/citizen_clothes/hat/chefs_hat/chefs_hat.clothing", "models/citizen_clothes/shirt/chef_shirt/chef_shirt.clothing", "models/citizen_clothes/vest/chefs_apron/chefs_apron.clothing", "models/citizen_clothes/trousers/jeans/jeans_black.clothing" ] }
	];

	public static string RandomRpName( bool? isFemale = null )
	{
		if ( isFemale == true ) return Game.Random.FromArray( FemaleFirstNames );
		if ( isFemale == false ) return Game.Random.FromArray( MaleFirstNames );
		return $"{Game.Random.FromArray( FirstNames )} {Game.Random.FromArray( LastNames )}";
	}

	/// <summary>
	/// Validates RP name per new_appearance/sh_shared.lua:6-27 (2..25 chars, Latin/Cyrillic/spaces only).
	/// Falls back to RandomRpName(isFemale) if invalid.
	/// </summary>
	public static string ValidateRpName( string name, bool? isFemale = null )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return RandomRpName( isFemale );
		var trimmed = name.Trim();
		if ( trimmed.Length < 2 || trimmed.Length > 25 ) return RandomRpName( isFemale );
		foreach ( char c in trimmed )
		{
			bool ok = c == ' '
				|| (c >= 'A' && c <= 'Z')
				|| (c >= 'a' && c <= 'z')
				|| (c >= '\u0400' && c <= '\u04FF');
			if ( !ok ) return RandomRpName( isFemale );
		}
		return trimmed;
	}

	public static ZOutfitPreset GetPreset( string id )
	{
		foreach ( var o in CivilianOutfits ) if ( o.Id == id ) return o;
		foreach ( var o in ClassOutfits ) if ( o.Id == id ) return o;
		return CivilianOutfits[0];
	}

	public static ZOutfitPreset RandomCivilian() => Game.Random.FromArray( CivilianOutfits );

	public static Clothing LoadClothing( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		var c = ResourceLibrary.Get<Clothing>( path );
		if ( c is not null ) return c;
		// Fallback partial match on filename for case/subfolder resilience
		var file = System.IO.Path.GetFileNameWithoutExtension( path );
		return ResourceLibrary.GetAll<Clothing>()
			.FirstOrDefault( x => x.ResourcePath.EndsWith( $"/{file}.clothing", StringComparison.OrdinalIgnoreCase ) );
	}
}

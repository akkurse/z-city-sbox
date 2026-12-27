namespace ZCity;

public static partial class ZCustomSpawnStore
{
	public static string SanitizeMapKey( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) ) return ZMapLoader.DefaultMapId;
		var s = ZMapLoader.NormalizeMapNamePublic( mapName ).ToLowerInvariant();
		var chars = new char[s.Length];
		for ( int i = 0; i < s.Length; i++ )
		{
			char c = s[i];
			chars[i] = char.IsLetterOrDigit( c ) || c == '_' || c == '-' || c == '.' ? c : '_';
		}
		return new string( chars );
	}

	private static string FilePathFor( string mapName ) => $"zcity/spawns/{SanitizeMapKey( mapName )}.json";

	public static List<ZCustomSpawnRecord> LoadForMap( string mapName, string alternateMapName = null )
	{
		string[] keys = string.IsNullOrWhiteSpace( alternateMapName )
			? [ mapName ]
			: [ mapName, alternateMapName ];

		foreach ( var key in keys )
		{
			if ( string.IsNullOrWhiteSpace( key ) ) continue;
			try
			{
				var path = FilePathFor( key );
				if ( FileSystem.Data.FileExists( path ) )
				{
					var raw = FileSystem.Data.ReadAllText( path );
					var list = System.Text.Json.JsonSerializer.Deserialize<List<ZCustomSpawnRecord>>( raw );
					if ( list is not null )
					{
						for ( int i = 0; i < list.Count; i++ )
						{
							var rec = list[i];
							if ( rec is not null )
								rec.Kind = (int)NormalizeToSimpleKind( rec.SpawnKind );
						}
						return list;
					}
				}
			}
			catch ( Exception ex )
			{
				Log.Warning( $"[Z-City] Failed loading custom spawns for '{key}': {ex.Message}" );
			}
		}
		return new List<ZCustomSpawnRecord>();
	}

	public static void SaveForMap( string mapName, List<ZCustomSpawnRecord> records )
	{
		try
		{
			FileSystem.Data.CreateDirectory( "zcity/spawns" );
			var json = System.Text.Json.JsonSerializer.Serialize( records ?? new List<ZCustomSpawnRecord>() );
			FileSystem.Data.WriteAllText( FilePathFor( mapName ), json );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Z-City] Failed saving custom spawns for '{mapName}': {ex.Message}" );
		}
	}
}

namespace ZCity;

public sealed class ZCustomSpawnRecord
{
	public int Kind { get; set; }
	public float X { get; set; }
	public float Y { get; set; }
	public float Z { get; set; }
	public float Yaw { get; set; }

	public ZSpawnKind SpawnKind => Enum.IsDefined( typeof( ZSpawnKind ), Kind ) ? (ZSpawnKind)Kind : ZSpawnKind.Player;
	public Vector3 Position => new( X, Y, Z );
	public Rotation Rotation => Rotation.FromYaw( Yaw );
}

public sealed record ZSpawnKindMeta(
	ZSpawnKind Kind,
	string ModeGroup,
	string ShortLabel,
	string FullLabel,
	Color Color );

/// <summary>
/// Per-map manual spawn point catalog &amp; persistent storage (zcity/spawns/&lt;map&gt;.json).
/// Uses 3 universal spawn categories shared by all gamemodes:
/// Homicide (FFA/DM/Solo), Team 1 (T/Rioters/Bloodz/Rebels/Suspects/Defenders/Co-op),
/// and Team 2 (CT/Police/SWAT/Grove/Combine/Enemies/Infected).
/// </summary>
public static partial class ZCustomSpawnStore
{
	public static readonly ZSpawnKindMeta[] Catalog =
	[
		new( ZSpawnKind.Player, "Homicide", "Homicide", "Homicide", new Color( 0.22f, 0.90f, 0.36f ) ),
		new( ZSpawnKind.TeamA,  "Team 1",   "Team 1",   "Team 1",   new Color( 0.96f, 0.42f, 0.16f ) ),
		new( ZSpawnKind.TeamB,  "Team 2",   "Team 2",   "Team 2",   new Color( 0.20f, 0.68f, 1.00f ) ),
	];

	public static readonly string[] ModeGroups =
	[
		"Homicide",
		"Team 1",
		"Team 2"
	];

	private static readonly Dictionary<ZSpawnKind, ZSpawnKindMeta> MetaByKind = Catalog.ToDictionary( x => x.Kind );

	/// <summary>
	/// Collapses legacy per-mode player/team spawn kinds into the 3 universal kinds
	/// (Player = Homicide, TeamA = Team 1, TeamB = Team 2), leaving non-player markers
	/// such as Loot and BombSites intact.
	/// </summary>
	public static ZSpawnKind NormalizeToSimpleKind( ZSpawnKind kind ) => kind switch
	{
		ZSpawnKind.TeamA
			or ZSpawnKind.RiotRioter
			or ZSpawnKind.GangBloodz
			or ZSpawnKind.CrisisSuspect
			or ZSpawnKind.DefensePlayer
			or ZSpawnKind.Hl2Rebel
			or ZSpawnKind.CoopPlayer => ZSpawnKind.TeamA,

		ZSpawnKind.TeamB
			or ZSpawnKind.Police
			or ZSpawnKind.CrisisSwat
			or ZSpawnKind.RiotLaw
			or ZSpawnKind.GangGroove
			or ZSpawnKind.DefenseEnemy
			or ZSpawnKind.Hl2Combine
			or ZSpawnKind.CoopEnemy
			or ZSpawnKind.Zombie => ZSpawnKind.TeamB,

		ZSpawnKind.Player => ZSpawnKind.Player,
		_ => kind
	};

	/// <summary>
	/// Strictly clamps any spawn kind to one of the 3 editor kinds (Homicide / Team 1 / Team 2).
	/// </summary>
	public static ZSpawnKind NormalizeEditorKind( ZSpawnKind kind )
	{
		var simple = NormalizeToSimpleKind( kind );
		return simple is ZSpawnKind.Player or ZSpawnKind.TeamA or ZSpawnKind.TeamB ? simple : ZSpawnKind.Player;
	}

	public static bool TryParseSimpleKind( string text, out ZSpawnKind kind )
	{
		kind = ZSpawnKind.Player;
		if ( string.IsNullOrWhiteSpace( text ) ) return false;

		var key = text.Trim().ToLowerInvariant().Replace( " ", "" ).Replace( "_", "" ).Replace( "-", "" );
		switch ( key )
		{
			case "homicide":
			case "hmcd":
			case "ffa":
			case "dm":
			case "solo":
			case "player":
			case "0":
				kind = ZSpawnKind.Player;
				return true;

			case "team1":
			case "teama":
			case "t1":
			case "t":
			case "1":
			case "red":
			case "terrorist":
			case "terrorists":
			case "rioter":
			case "rioters":
			case "bloodz":
			case "rebel":
			case "rebels":
			case "suspect":
			case "suspects":
			case "defender":
			case "defenders":
				kind = ZSpawnKind.TeamA;
				return true;

			case "team2":
			case "teamb":
			case "t2":
			case "ct":
			case "2":
			case "blue":
			case "police":
			case "swat":
			case "law":
			case "grove":
			case "groove":
			case "combine":
			case "enemy":
			case "enemies":
			case "zombie":
			case "infected":
				kind = ZSpawnKind.TeamB;
				return true;
		}

		if ( Enum.TryParse<ZSpawnKind>( text.Trim(), true, out var parsed ) )
		{
			kind = NormalizeEditorKind( parsed );
			return true;
		}
		return false;
	}

	public static ZSpawnKindMeta GetMeta( ZSpawnKind kind )
	{
		var simple = NormalizeToSimpleKind( kind );
		if ( MetaByKind.TryGetValue( simple, out var m ) ) return m;
		return new( kind, kind.ToString(), kind.ToString(), kind.ToString(), Color.White );
	}

	public static ZSpawnKind NextKind( ZSpawnKind current )
	{
		current = NormalizeEditorKind( current );
		for ( int i = 0; i < Catalog.Length; i++ )
		{
			if ( Catalog[i].Kind == current )
				return Catalog[(i + 1) % Catalog.Length].Kind;
		}
		return Catalog[0].Kind;
	}

	public static ZSpawnKind PrevKind( ZSpawnKind current )
	{
		current = NormalizeEditorKind( current );
		for ( int i = 0; i < Catalog.Length; i++ )
		{
			if ( Catalog[i].Kind == current )
				return Catalog[(i - 1 + Catalog.Length) % Catalog.Length].Kind;
		}
		return Catalog[0].Kind;
	}

	// Client-side deserialization cache for ZHostDebugOverlay & ZGameMenu
	private static string _cachedJson = "";
	private static List<ZCustomSpawnRecord> _cachedList = new();

	public static List<ZCustomSpawnRecord> GetSyncedClientSpawns()
	{
		var gm = ZGameManager.Current;
		string json = gm.IsValid() ? (gm.SyncedCustomSpawnsJson ?? "[]") : "[]";
		if ( !string.Equals( json, _cachedJson, StringComparison.Ordinal ) )
		{
			_cachedJson = json;
			try
			{
				_cachedList = System.Text.Json.JsonSerializer.Deserialize<List<ZCustomSpawnRecord>>( json ) ?? new();
			}
			catch
			{
				_cachedList = new();
			}
		}
		return _cachedList;
	}
}

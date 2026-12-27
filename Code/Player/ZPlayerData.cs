namespace ZCity;

/// <summary>
/// Persistent per-player networked session state (survives death/respawn across rounds).
/// </summary>
public sealed partial class ZPlayerData : Component
{
	[Sync( SyncFlags.FromHost )] public string DisplayName { get; set; } = "Player";
	[Sync( SyncFlags.FromHost )] public ulong SteamId { get; set; }
	[Sync( SyncFlags.FromHost )] public string RpName { get; set; } = "Alex Volkov";
	[Sync( SyncFlags.FromHost )] public string PreferredRpName { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string PreferredOutfit { get; set; } = "civ_hoodie";
	[Sync( SyncFlags.FromHost )] public string OutfitId { get; set; } = "civ_hoodie";
	[Sync( SyncFlags.FromHost )] public string CitizenModelKey { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string JacketKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string PantsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string BootsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public int FacemapIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public int GloveIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public string HatAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string FaceAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string BodyAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public int SlugcatVariant { get; set; }
	[Sync( SyncFlags.FromHost )] public Color NameColor { get; set; } = Color.White;
	[Sync( SyncFlags.FromHost )] public float ColorR { get; set; } = 0.72f;
	[Sync( SyncFlags.FromHost )] public float ColorG { get; set; } = 0.12f;
	[Sync( SyncFlags.FromHost )] public float ColorB { get; set; } = 0.12f;
	[Sync( SyncFlags.FromHost )] public bool IsBot { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsSpectator { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsAlive { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsIncapacitated { get; set; }
	[Sync( SyncFlags.FromHost )] public ZRole Role { get; set; } = ZRole.None;
	[Sync( SyncFlags.FromHost )] public ZTraitorSubRole TraitorSubRole { get; set; } = ZTraitorSubRole.Standard;
	[Sync( SyncFlags.FromHost )] public ZProfession Profession { get; set; } = ZProfession.Civilian;
	[Sync( SyncFlags.FromHost )] public ZTeam Team { get; set; } = ZTeam.None;
	[Sync( SyncFlags.FromHost )] public ZPlayerClassId PlayerClass { get; set; } = ZPlayerClassId.Default;
	[Sync( SyncFlags.FromHost )] public string SubClass { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public int Kills { get; set; }
	[Sync( SyncFlags.FromHost )] public int Deaths { get; set; }
	[Sync( SyncFlags.FromHost )] public int Suicides { get; set; }
	[Sync( SyncFlags.FromHost )] public int Money { get; set; }
	[Sync( SyncFlags.FromHost )] public int Experience { get; set; }
	[Sync( SyncFlags.FromHost )] public float Skill { get; set; }
	[Sync( SyncFlags.FromHost )] public float Guilt { get; set; }
	[Sync( SyncFlags.FromHost )] public float Karma { get; set; } = 100f;
	[Sync( SyncFlags.FromHost )] public float KarmaGain { get; set; } = 0.75f;
	[Sync( SyncFlags.FromHost )] public int RadioChannelTenths { get; set; } = 886; // 88.6 MHz
	[Sync( SyncFlags.FromHost )] public bool RadioEnabled { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public string LastDeathCause { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public Guid LastTkAttackerId { get; set; }
	[Sync( SyncFlags.FromHost )] public float ForgivePromptUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float ForgiveKarmaAmount { get; set; }
	[Sync( SyncFlags.FromHost )] public int BotId { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid ActivePlayerId { get; set; }

	public Color PlayerColor => new Color( Math.Clamp( ColorR, 0f, 1f ), Math.Clamp( ColorG, 0f, 1f ), Math.Clamp( ColorB, 0f, 1f ) );
	public float RadioMhz => Math.Clamp( RadioChannelTenths, 875, 1080 ) / 10f;
	public float LastAttackedAt;
	public float NextKarmaRegen;

	private ZPlayer _activePlayer;
	public ZPlayer ActivePlayer
	{
		get
		{
			if ( !_activePlayer.IsValid() && ActivePlayerId != Guid.Empty && Scene.IsValid() )
				_activePlayer = Scene.Directory.FindByGuid( ActivePlayerId )?.GetComponent<ZPlayer>();
			return _activePlayer;
		}
		set
		{
			_activePlayer = value;
			if ( Networking.IsHost )
				ActivePlayerId = value.IsValid() ? value.GameObject.Id : Guid.Empty;
		}
	}

	private ZProximityVoice _cachedVoice;
	public ZProximityVoice VoiceEmitter => _cachedVoice.IsValid()
		? _cachedVoice
		: (_cachedVoice = GetComponent<ZProximityVoice>() ?? GetComponentInChildren<ZProximityVoice>());

	private sealed class ZKarmaSaveData
	{
		public float Karma { get; set; } = 100f;
	}

	private const string KarmaSaveFile = "zcity/karma.json";
	private static readonly List<ZPlayerData> _all = new();
	private static Scene _registryScene;
	private static ZPlayerData _cachedLocal;
	private bool _savedExperienceApplied;
	private bool _savedKarmaApplied;

	public static IReadOnlyList<ZPlayerData> AllList => GetValidAll();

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
		foreach ( var d in scene.GetAllComponents<ZPlayerData>() )
		{
			if ( d.IsValid() && d.Active )
				_all.Add( d );
		}
	}

	private static List<ZPlayerData> GetValidAll()
	{
		var active = Game.ActiveScene;
		EnsureRegistryScene( active );
		for ( int i = _all.Count - 1; i >= 0; i-- )
		{
			var d = _all[i];
			if ( !d.IsValid() || !d.Active || d.Scene != active )
				_all.RemoveAt( i );
		}
		return _all;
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
		if ( _cachedLocal == this ) _cachedLocal = null;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			NextKarmaRegen = Time.Now + 120f;
			ClampVitals();
		}

		// Load persisted session Karma on owning human client (sv_guilt.lua:53-64)
		if ( !IsBot && !Application.IsDedicatedServer && (!Networking.IsActive || Network.Owner == Connection.Local) )
		{
			try
			{
				if ( FileSystem.Data.FileExists( KarmaSaveFile ) )
				{
					var saved = FileSystem.Data.ReadJson<ZKarmaSaveData>( KarmaSaveFile );
					if ( saved is not null && float.IsFinite( saved.Karma ) && saved.Karma >= 0f )
						ApplySavedKarmaRpc( saved.Karma );
				}
			}
			catch { }
		}
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		// Authentic Z-City unconditional 120s periodic karma regeneration (sv_guilt.lua:302-310)
		if ( !IsBot && !IsSpectator && Time.Now >= NextKarmaRegen )
		{
			NextKarmaRegen = Time.Now + 120f;
			float gain = Karma > 100f ? 0.1f : (KarmaGain > 0f ? KarmaGain : 0.75f);
			Karma = Math.Clamp( Karma + gain, 0f, 120f );
			if ( !Networking.IsActive || Network.Owner is not null )
				SaveLocalKarmaRpc( Karma );
		}

		// Clear stale player reference if ActivePlayer was destroyed externally
		if ( (_activePlayer is not null && !_activePlayer.IsValid()) || (ActivePlayerId != Guid.Empty && !ActivePlayer.IsValid()) )
		{
			ActivePlayer = null;
			IsAlive = false;
			IsIncapacitated = false;
		}
	}

	protected override void OnDestroy()
	{
		_all.Remove( this );
		if ( _cachedLocal == this ) _cachedLocal = null;
		if ( Networking.IsHost )
		{
			if ( ActivePlayer.IsValid() )
				ActivePlayer.GameObject.Destroy();

			// Clean up any lingering ZSpectator owned by a disconnected human connection (never touches bots)
			var owner = Network.Owner;
			if ( !IsBot && owner is not null && Scene.IsValid() )
			{
				foreach ( var spec in Scene.GetAllComponents<ZSpectator>().ToArray() )
				{
					if ( spec.IsValid() && spec.Network.Owner == owner )
						spec.GameObject.Destroy();
				}
			}
		}
		ActivePlayer = null;
	}

	public static ZPlayerData For( Connection conn )
	{
		if ( conn is null ) return null;
		var list = GetValidAll();
		for ( int i = 0; i < list.Count; i++ )
		{
			var x = list[i];
			if ( x.IsValid() && !x.IsBot && x.Network.Owner == conn )
				return x;
		}
		return null;
	}

	public static ZPlayerData Local
	{
		get
		{
			var conn = Connection.Local;
			if ( conn is null ) return null;
			if ( _cachedLocal.IsValid() && _cachedLocal.Active && !_cachedLocal.IsBot
				&& _cachedLocal.Scene == Game.ActiveScene && _cachedLocal.Network.Owner == conn )
				return _cachedLocal;
			_cachedLocal = For( conn );
			return _cachedLocal;
		}
	}

	public static IReadOnlyList<ZPlayerData> All() => GetValidAll();

	public string GetSkillMedalId() => ZMath.GetSkillMedal( Skill );
	public int GetXpBand() => ZMath.GetXpBand( Experience );

	public string GetRankMedal()
	{
		var id = ZMath.GetSkillMedal( Skill );
		if ( string.IsNullOrEmpty( id ) ) return "Cu";
		return char.ToUpperInvariant( id[0] ) + id.Substring( 1 );
	}

	[Rpc.Owner]
	public void SaveLocalExperienceRpc( int exp, float skill, int kills, int deaths, int suicides )
	{
		if ( IsBot ) return;
		ZAppearanceDatabase.SaveLocalExperience( new ZExperienceSaveData
		{
			Experience = Math.Clamp( exp, 0, 500000 ),
			Skill = float.IsFinite( skill ) ? Math.Clamp( skill, 0f, 100f ) : 0f,
			Kills = Math.Clamp( kills, 0, 100000 ),
			Deaths = Math.Clamp( deaths, 0, 100000 ),
			Suicides = Math.Clamp( suicides, 0, 100000 )
		} );
		SaveLocalKarmaInternal( Karma );
	}

	[Rpc.Owner]
	public void SaveLocalKarmaRpc( float karma )
	{
		if ( IsBot ) return;
		SaveLocalKarmaInternal( karma );
	}

	private static void SaveLocalKarmaInternal( float karma )
	{
		try
		{
			float safe = float.IsFinite( karma ) ? Math.Clamp( karma, 0f, 120f ) : 100f;
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteJson( KarmaSaveFile, new ZKarmaSaveData { Karma = safe } );
		}
		catch { }
	}


	[Rpc.Host]
	public void ApplySavedKarmaRpc( float karma )
	{
		Server_ApplySavedKarma( karma );
	}

	[Rpc.Host]
	public void ApplySavedExperienceRpc( int exp, float skill, int kills, int deaths, int suicides )
	{
		Server_ApplySavedExperience( exp, skill, kills, deaths, suicides );
	}
}

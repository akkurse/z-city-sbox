using Sandbox.Audio;

namespace ZCity;

/// <summary>
/// Faithful port of Z-City's Dynamic Music V1 (lua/homigrad/dynmusic/) and
/// Dynamic Music V2 multi-stem Overdose player (lua/homigrad/dynamic_music_v2/ for noradrenaline).
/// Attached automatically to ZGameManager; runs strictly client-side on the Music mixer.
/// </summary>
public sealed class ZDynamicMusic : Component
{
	public static ZDynamicMusic Current { get; private set; }
	public static float Threaded { get; set; }

	private static readonly string[] SplinterCellThemes = [ "bank", "battery", "displace", "lighthouse", "penthouse" ];
	private static readonly string[] SandboxPacks = [ "mirrors_edge", "swat4", "splinter_cell" ];

	// Exact dynmusic/sh_packs.lua:41-109 Mirror's Edge sequences: (ambient, combat[1..4), peak[4..99))
	private static readonly (string Amb, string Mid, string High)[] MirrorsEdgeSequences =
	[
		( "/a1.", "/c1.", null ),
		( "/a2.", "/c2.", null ),
		( "/a3.", "/c4.", "/c3." ),
		( "/a4.", "/c6.", "/c5." ),
		( "/a5.", "/c6.", "/c7." ),
		( "/a6.", "/c10.", "/c9." ),
		( "/a7.", "/c9.", "/c10." ),
		( "/a8.", "/c12.", "/c13." ),
		( "/a9.", "/c15.", "/c14." ),
	];

	// Exact sh_music_packs.lua:250-294 Overdose stem weights (/2 normalized) per preset [0..5] across [kick, perc, synth_bass, synth_keys, weird]
	private static readonly float[][] OverdosePresetMix =
	[
		[ 0.0f, 0.0f, 0.0f, 0.0f, 0.0f ], // 0: silent
		[ 0.0f, 0.0f, 0.25f, 0.0f, 1.0f ], // 1: onset (bass 0.5, weird 2.0; synth_keys commented out in Lua)
		[ 0.5f, 0.25f, 0.35f, 0.0f, 0.0f ], // 2: ramp (kick 1.0, perc 0.5, bass 0.7)
		[ 0.5f, 0.5f, 1.0f, 0.0f, 0.25f ], // 3: combat (kick 1.0, perc 1.0, bass 2.0, weird 0.5)
		[ 0.5f, 0.5f, 1.0f, 0.5f, 1.0f ], // 4: surge (kick 1.0, perc 1.0, bass 2.0, keys 1.0, weird 2.0)
		[ 1.0f, 0.5f, 1.0f, 0.5f, 1.0f ], // 5: peak overdose (kick 2.0, perc 1.0, bass 2.0, keys 1.0, weird 2.0)
	];

	private sealed class TrackLayer
	{
		public string Path;
		public float MinThreat;
		public float MaxThreat;
		public float VolMul;
		public int MaxRepeats;
		public int Repeats;
		public float CurrentVol;
		public bool Started;
		public SoundHandle Handle;

		public void Stop( float fade = 0.6f )
		{
			try { if ( Handle.IsValid() ) Handle.Stop( fade ); } catch { }
			Handle = null;
			CurrentVol = 0f;
			Started = false;
		}
	}

	private readonly List<TrackLayer> _v1Layers = new();
	private string _activePack = "";
	private bool _v1Initialized;

	// Dynamic Music V2 ("overdose", 5 synchronized stems for FURY-16 / noradrenaline)
	private readonly SoundHandle[] _v2Handles = new SoundHandle[5];
	private readonly SoundFile[] _v2Files = new SoundFile[5];
	private readonly float[] _v2Vols = new float[5];
	private bool _v2Active;
	private bool _v2StartedStems;
	private float _noradStartTime;
	private float _nextV2Retry;

	public static void AddPanic( float amount )
	{
		if ( Application.IsDedicatedServer || amount <= 0f || float.IsNaN( amount ) ) return;
		// Clamp to 5.0f so Mirror's Edge peak tracks (MinThreat = 4.0f) stay reachable past dt*0.2f decay (#450 #1)
		Threaded = Math.Clamp( Threaded + amount, 0f, 5f );
	}

	public static void SkipTrack()
	{
		if ( Current.IsValid() )
		{
			Current.StopV1( 0.4f );
			Current._v1Initialized = false;
			Current._activePack = "";
		}
	}

	protected override void OnAwake()
	{
		Current = this;
		Threaded = 0f;
	}

	protected override void OnDisabled()
	{
		StopAll( 0.2f );
	}

	protected override void OnDestroy()
	{
		StopAll( 0f );
		if ( Current == this ) Current = null;
	}

	public void StopAll( float fade = 0.5f )
	{
		StopV1( fade );
		StopV2( fade );
		_activePack = "";
		_v1Initialized = false;
		Threaded = 0f;
	}

	private void StopV1( float fade )
	{
		foreach ( var l in _v1Layers ) l.Stop( fade );
		_v1Layers.Clear();
	}

	private void StopV2( float fade )
	{
		for ( int i = 0; i < _v2Handles.Length; i++ )
		{
			try { if ( _v2Handles[i].IsValid() ) _v2Handles[i].Stop( fade ); } catch { }
			_v2Handles[i] = null;
			_v2Files[i] = null;
			_v2Vols[i] = 0f;
		}
		_v2Active = false;
		_v2StartedStems = false;
		_nextV2Retry = 0f;
	}

	private static SoundHandle PlayMusicFile( SoundFile sf, float volume )
	{
		if ( sf is null || !sf.IsValid ) return null;
		var h = Sound.PlayFile( sf );
		if ( h.IsValid() )
		{
			var musicMixer = Mixer.FindMixerByName( "Music" );
			if ( musicMixer is not null ) h.TargetMixer = musicMixer;
			h.ListenLocal = true;
			h.Volume = volume;
		}
		return h;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || Scene.IsEditor ) return;
		var gm = ZGameManager.Current;
		var ply = ZPlayer.Local;
		var org = ply.IsValid() ? ply.Organism : null;
		bool alive = ply.IsValid() && org.IsValid() && org.Alive && !org.Otrub;

		if ( !gm.IsValid() || gm.State is ZRoundState.RoundEnd or ZRoundState.Waiting or ZRoundState.Preparing or ZRoundState.MapVote )
		{
			if ( _v1Layers.Count > 0 || _v2Active || _v1Initialized )
				StopAll( 0.8f );
			return;
		}

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.1f );

		// Dynamic Music V2: FURY-16 noradrenaline overdose stems take priority (cl_noradrenaline.lua:50)
		bool wantNorad = alive && org.Noradrenaline > 0.0001f;
		TickV2( wantNorad, ply, org, dt );

		// Dynamic Music V1 threat update (exact dynmusic/cl_init.lua:76,80 using transient AdrenalineAdd, incl. negative beta-blockers)
		if ( !alive )
		{
			Threaded = 0f;
		}
		else
		{
			float adr = org.AdrenalineAdd;
			Threaded = Math.Clamp( Threaded + dt * 100f * (adr / MathF.Max( adr * 25f - 0.2f, 20f )), 0f, 5f );
			Threaded = Math.Max( 0f, Threaded - dt * 0.2f );
		}

		bool allowV1 = alive && !wantNorad && ZConVars.DynamicMusic && ZConVars.MusicVolume > 0.001f && gm.State == ZRoundState.Active;
		if ( !ZGModContent.IsGModMounted )
		{
			if ( _v1Layers.Count > 0 ) StopV1( 0.4f );
			return;
		}

		string desiredPack = PickPackForMode( gm.ModeId );
		if ( string.IsNullOrEmpty( desiredPack ) )
		{
			if ( _v1Layers.Count > 0 || _v1Initialized ) { StopV1( 0.8f ); _activePack = ""; _v1Initialized = false; }
			return;
		}

		if ( !_v1Initialized || _activePack != desiredPack )
		{
			BuildPack( desiredPack );
			_activePack = desiredPack;
			_v1Initialized = true;
		}

		float master = Math.Clamp( ZConVars.MusicVolume, 0f, 1f );
		float fadeUpStep = MathF.Max( Threaded / 1000f, 0.001f ) * (dt * 60f);
		float deathFadeStep = dt * 1.25f;
		bool needRebuild = false;

		foreach ( var l in _v1Layers )
		{
			bool inBand = allowV1 && Threaded >= l.MinThreat && Threaded < l.MaxThreat;
			float target = inBand ? (l.VolMul * master) : 0f;
			float step = !alive ? deathFadeStep : (inBand ? fadeUpStep : MathF.Max( fadeUpStep, dt * 0.22f ));
			l.CurrentVol = ZMath.Approach( l.CurrentVol, target, step );

			if ( l.CurrentVol > 0.008f )
			{
				bool needsStart = !l.Handle.IsValid() || l.Handle.Finished;
				if ( needsStart )
				{
					// Never restart a track while dead, disabled, or fading out!
					if ( !inBand )
					{
						l.Stop( 0.15f );
						continue;
					}
					if ( l.Started )
					{
						l.Repeats++;
						l.Started = false;
						if ( l.MaxRepeats > 0 && l.Repeats >= l.MaxRepeats )
						{
							needRebuild = true;
							continue;
						}
					}
					var sf = ZGModContent.TryGetSoundFile( l.Path );
					if ( sf is not null )
					{
						var h = PlayMusicFile( sf, l.CurrentVol );
						if ( h.IsValid() )
						{
							l.Handle = h;
							l.Started = true;
						}
					}
				}
				else
				{
					l.Handle.Volume = l.CurrentVol;
				}
			}
			else if ( l.Handle.IsValid() || l.Started )
			{
				l.Stop( 0.25f );
			}
		}

		if ( needRebuild && allowV1 )
			BuildPack( _activePack );
	}

	private void TickV2( bool wantNorad, ZPlayer ply, ZOrganism org, float dt )
	{
		if ( !wantNorad || !ZGModContent.IsGModMounted )
		{
			if ( _v2Active ) StopV2( 0.8f );
			return;
		}

		if ( !_v2Active )
		{
			_v2Active = true;
			_v2StartedStems = false;
			_noradStartTime = Time.Now;
			_nextV2Retry = 0f;
			if ( ZConVars.MusicVolume > 0.001f )
			{
				float startVol = 0.7f * Math.Clamp( ZConVars.MusicVolume, 0f, 1f );
				var startSf = ZGModContent.TryGetSoundFile( ZGModAssets.SndNoradStart );
				if ( startSf is not null ) PlayMusicFile( startSf, startVol );
				else ZGModContent.TryPlayMountedSound( ZGModAssets.SndNoradStart, null, startVol, 1f );
			}
			foreach ( var p in ZGModAssets.MusicOverdose )
				ZGModContent.PreloadSound( p );
		}

		int stemCount = Math.Min( _v2Handles.Length, ZGModAssets.MusicOverdose.Length );
		if ( stemCount <= 0 ) return;

		if ( !_v2StartedStems )
		{
			for ( int i = 0; i < stemCount; i++ )
			{
				_v2Files[i] = ZGModContent.TryGetSoundFile( ZGModAssets.MusicOverdose[i] );
				if ( _v2Files[i] is null ) return; // wait until all stems are ready so they start in sync
			}
			for ( int i = 0; i < stemCount; i++ )
			{
				_v2Handles[i] = PlayMusicFile( _v2Files[i], 0f );
				_v2Vols[i] = 0f;
			}
			_v2StartedStems = true;
			_nextV2Retry = Time.Now + 1.0f;
		}

		float timediff = Time.Now - _noradStartTime;
		int preset = org.Noradrenaline > 1.5f ? 5
			: timediff < 3f ? 1
			: timediff < 8f ? 2
			: org.Noradrenaline > 0.6f ? 3
			: org.Noradrenaline > 0.3f ? 2
			: org.Noradrenaline > 0.1f ? 1
			: 0;
		Vector3 charVel = ply.IsValid()
			? (ply.Fake?.IsFaked == true ? ply.Fake.GetPelvisVelocity() : ply.GetVelocity())
			: Vector3.Zero;
		if ( charVel.LengthSquared > 650f * 650f ) preset = Math.Min( 5, preset + 1 );
		preset = Math.Clamp( preset, 0, OverdosePresetMix.Length - 1 );

		float master = Math.Clamp( ZConVars.MusicVolume, 0f, 1f );

		// Loop synchronized stems only when stem 0 genuinely finished (or after retry cooldown if invalid)
		bool leadFinished = _v2Handles[0].IsValid() && _v2Handles[0].Finished;
		bool leadMissingRetry = !_v2Handles[0].IsValid() && Time.Now >= _nextV2Retry;
		bool restartLoop = leadFinished || leadMissingRetry;
		if ( restartLoop ) _nextV2Retry = Time.Now + 1.0f;

		var mix = OverdosePresetMix[preset];
		for ( int i = 0; i < stemCount; i++ )
		{
			if ( restartLoop )
			{
				try { if ( _v2Handles[i].IsValid() ) _v2Handles[i].Stop( 0f ); } catch { }
				var sf = ZGModContent.TryGetSoundFile( ZGModAssets.MusicOverdose[i] );
				_v2Handles[i] = PlayMusicFile( sf, _v2Vols[i] );
			}
			float target = (i < mix.Length ? mix[i] : 0f) * master;
			_v2Vols[i] = ZMath.LerpFT( 0.02f, _v2Vols[i], target, dt );
			if ( _v2Handles[i].IsValid() ) _v2Handles[i].Volume = _v2Vols[i];
		}
	}

	private static string PickPackForMode( ZGameModeId mode ) => mode switch
	{
		ZGameModeId.DM or ZGameModeId.Superfighters or ZGameModeId.ScugArena => "mirrors_edge",
		ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.CrisisResponse => "swat4",
		ZGameModeId.Coop or ZGameModeId.HL2DM or ZGameModeId.Defense => "hl_coop",
		ZGameModeId.Homicide or ZGameModeId.HomicideFear or ZGameModeId.Pathowogen or ZGameModeId.GangWars or ZGameModeId.Riot => "splinter_cell",
		ZGameModeId.Sandbox => ZConVars.SandboxMusic ? "sandbox" : "",
		_ => ""
	};

	private static string PickThemeMatch( string[] pool, string themeToken )
	{
		if ( pool is null || pool.Length == 0 || string.IsNullOrEmpty( themeToken ) ) return null;
		var matched = pool.Where( p => p.Contains( themeToken, StringComparison.OrdinalIgnoreCase ) ).ToArray();
		return matched.Length > 0 ? Game.Random.FromArray( matched ) : null;
	}

	private void BuildPack( string pack )
	{
		StopV1( 0.6f );
		if ( pack == "sandbox" )
			pack = Game.Random.FromArray( SandboxPacks );

		switch ( pack )
		{
			case "mirrors_edge":
				if ( ZGModAssets.MusicMedgeAmb.Length > 0 && ZGModAssets.MusicMedgeComb.Length > 0 )
				{
					var seq = Game.Random.FromArray( MirrorsEdgeSequences );
					string amb = PickThemeMatch( ZGModAssets.MusicMedgeAmb, seq.Amb );
					string mid = PickThemeMatch( ZGModAssets.MusicMedgeComb, seq.Mid );
					string high = seq.High is not null ? PickThemeMatch( ZGModAssets.MusicMedgeComb, seq.High ) : null;
					if ( !string.IsNullOrEmpty( amb ) ) AddLayer( amb, 0f, 1f, 0.1f, 0 );
					if ( !string.IsNullOrEmpty( mid ) ) AddLayer( mid, 1f, high is not null ? 4f : 99f, 1.0f, 0 );
					if ( !string.IsNullOrEmpty( high ) ) AddLayer( high, 4f, 99f, 1.0f, 0 );
				}
				break;
			case "swat4":
				if ( ZGModAssets.MusicSwatAmb.Length > 0 && ZGModAssets.MusicSwatComb.Length > 0 )
				{
					int maxIdx = Math.Min( ZGModAssets.MusicSwatAmb.Length, ZGModAssets.MusicSwatComb.Length ) - 1;
					int idx = Game.Random.Int( 0, maxIdx );
					AddLayer( ZGModAssets.MusicSwatAmb[idx], 0f, 1f, 0.25f, 0 );
					AddLayer( ZGModAssets.MusicSwatComb[idx], 1f, 99f, 1.0f, 3 );
				}
				break;
			case "hl_coop":
				if ( ZGModAssets.MusicHlCoop.Length > 0 )
					AddLayer( Game.Random.FromArray( ZGModAssets.MusicHlCoop ), 1.0f, 99f, 1.0f, 0 );
				break;
			case "splinter_cell":
				{
					// Keep all 4 Splinter Cell intensity layers in the same musical theme (sh_packs.lua:146-188)
					string theme = Game.Random.FromArray( SplinterCellThemes );
					string token = $"/{theme}(";
					var calm = PickThemeMatch( ZGModAssets.MusicScCalm, token ) ?? Game.Random.FromArray( ZGModAssets.MusicScCalm );
					var susp = PickThemeMatch( ZGModAssets.MusicScSusp, token ) ?? Game.Random.FromArray( ZGModAssets.MusicScSusp );
					var battle = PickThemeMatch( ZGModAssets.MusicScBattle, token ) ?? Game.Random.FromArray( ZGModAssets.MusicScBattle );
					var intense = PickThemeMatch( ZGModAssets.MusicScIntense, token ) ?? Game.Random.FromArray( ZGModAssets.MusicScIntense );
					if ( !string.IsNullOrEmpty( calm ) ) AddLayer( calm, 0f, 0.5f, 0.3f, 0 );
					if ( !string.IsNullOrEmpty( susp ) ) AddLayer( susp, 0.5f, 1f, 0.7f, 0 );
					if ( !string.IsNullOrEmpty( battle ) ) AddLayer( battle, 1f, 3f, 1.0f, 0 );
					if ( !string.IsNullOrEmpty( intense ) ) AddLayer( intense, 3f, 99f, 1.0f, 0 );
				}
				break;
		}
		foreach ( var l in _v1Layers )
			ZGModContent.PreloadSound( l.Path );
	}

	private void AddLayer( string path, float minT, float maxT, float volMul, int maxRepeats )
	{
		_v1Layers.Add( new TrackLayer { Path = path, MinThreat = minT, MaxThreat = maxT, VolMul = volMul, MaxRepeats = maxRepeats } );
	}
}

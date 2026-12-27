namespace ZCity;

/// <summary>
/// Runtime bridge to s&box's native SourceEngine mount for Garry's Mod Workshop content
/// (3657294321 Z-City Content, 3257937532 Zcity appearance content), CS:S, and HL2.
/// Always falls back seamlessly to built-in s&box models and synthesized sounds if a game is absent.
/// </summary>
public static class ZGModContent
{
	public static bool IsInitialized { get; private set; }
	public static bool IsPackBundled { get; private set; }
	public static bool IsGModMounted { get; private set; }
	public static bool IsCssMounted { get; private set; }
	public static bool IsHl2Mounted { get; private set; }
	public static int ResolvedModelCount { get; private set; }
	public static int BundledModelCount { get; private set; }
	public static int IndexGeneration { get; private set; }
	public static int BundledCount => BundledPaths.Count;
	public static int KnownCount => KnownPaths.Count + BundledPaths.Count;
	public static string ActiveGModPrefix { get; private set; } = "mount://gmod/";

	private static bool _initStarted;
	private static bool _externalMountsLoaded;
	private static Task _externalMountTask;
	private static readonly HashSet<string> BundledPaths = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> KnownPaths = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, Model> ModelCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, List<Action<Model>>> ModelWaiters = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> ModelFailed = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, SoundFile> SoundCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> SoundLoading = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> SoundFailed = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, string> ResolvedPathCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, Material> CalibratedWeaponMatCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, Material> ClampedPhongMatCache = new( StringComparer.OrdinalIgnoreCase );

	private static readonly string[] GModCandidatePrefixes =
	[
		"mount://gmod/",
		"mount://gmod/addons/zcity_content/",
		"mount://gmod/addons/zcity_appearance/",
		"mount://gmod/addons/rnch_zcity_test/"
	];

	public static async Task InitializeAsync()
	{
		if ( _initStarted && (BundledPaths.Count > 0 || KnownPaths.Count > 0) ) return;
		_initStarted = true;

		try
		{
			// 1. Scan natively bundled Workshop assets in Assets/zcity_pack/ FIRST (<0.1s).
			// When fully bundled, skip the 303k-file GMod/HL2/CS:S mount scan at boot (eliminates 66-87s startup stall);
			// external mounts are loaded lazily only if a user opens the GMod map browser (EnsureExternalMountsForMapsAsync).
			RebuildIndex( includeExternalMounts: false );

			if ( !IsPackBundled )
			{
				await TryMountAsync( "gmod" );
				await TryMountAsync( "css" );
				await TryMountAsync( "hl2" );
				RebuildIndex( includeExternalMounts: true );
				_externalMountsLoaded = true;
			}

			IsInitialized = true;

			Log.Info( $"[Z-City] Content ready: bundled={IsPackBundled} ({BundledPaths.Count} files, {BundledModelCount} models), gmod={IsGModMounted} ({ActiveGModPrefix}), css={IsCssMounted}, hl2={IsHl2Mounted}, known={KnownCount}, weaponModels={ResolvedModelCount}/{ZGModAssets.Weapons.Count}" );

			// Warm up core Z-City audio files asynchronously in small batches so Frame 1 has zero loading hitch
			if ( !Application.IsDedicatedServer && (IsPackBundled || BundledPaths.Count > 0 || IsGModMounted || IsHl2Mounted || IsCssMounted) )
			{
				_ = PreloadCoreAudioAsync( IndexGeneration );
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Z-City] Mount initialization fell back to built-in assets: {ex.Message}" );
			IsInitialized = true;
			IndexGeneration++;
		}
	}

	/// <summary>
	/// Lazily mounts optional external GMod/CS:S/HL2 Steam packages ONLY when needed for external GMod .bsp map discovery.
	/// Never runs on normal startup when zcity_pack/ is bundled.
	/// </summary>
	public static Task EnsureExternalMountsForMapsAsync()
	{
		if ( _externalMountsLoaded ) return Task.CompletedTask;
		if ( _externalMountTask is not null ) return _externalMountTask;
		_externalMountTask = LoadExternalMountsInternalAsync();
		return _externalMountTask;
	}

	private static async Task LoadExternalMountsInternalAsync()
	{
		try
		{
			await TryMountAsync( "gmod" );
			await TryMountAsync( "css" );
			await TryMountAsync( "hl2" );

			IndexMount( "gmod", out bool gm );
			IndexMount( "css", out bool cs ); IsCssMounted = cs;
			IndexMount( "hl2", out bool hl ); IsHl2Mounted = hl;
			IsGModMounted = gm || IsPackBundled;
			_cachedMaps = null;
			_externalMountsLoaded = true;
		}
		catch { _externalMountsLoaded = true; }
		finally { _externalMountTask = null; }
	}

	private static async Task PreloadCoreAudioAsync( int gen )
	{
		if ( Application.IsDedicatedServer ) return;
		try
		{
			// Let Play Mode Frame 1 render cleanly before starting batched audio preloads
			await GameTask.Delay( 50 );
			if ( gen != IndexGeneration ) return;

			var coreQueue = new List<string>( 256 );
			void AddAll( IEnumerable<string> items ) { foreach ( var s in items ) coreQueue.Add( s ); }

			// Priority batch #1: all round-start & round-end mode stingers so rapid mode switches never hit a cold cache
			coreQueue.Add( ZGModAssets.SndPsycho );
			coreQueue.Add( ZGModAssets.SndShining );
			coreQueue.Add( ZGModAssets.SndDisaster );
			coreQueue.Add( ZGModAssets.SndPanic );
			coreQueue.Add( ZGModAssets.SndWildWest );
			coreQueue.Add( ZGModAssets.SndJihad );
			coreQueue.Add( ZGModAssets.SndHl2Mode );
			coreQueue.Add( ZGModAssets.SndDeathmatch );
			coreQueue.Add( ZGModAssets.SndWarningBell );
			coreQueue.Add( "mount://gmod/sound/csgo_round.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/riot.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/music_themes/ghetto_start.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/hellyeah.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/criresp/barricadedsuspectstart.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/snd_jack_hmcd_policesiren.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/criresp/failedSWAT.mp3.vsnd" );

			foreach ( var kv in ZGModAssets.SoundOverrides ) coreQueue.Add( kv.Value );
			AddAll( ZGModAssets.BoneCracks );
			AddAll( ZGModAssets.MalePains );
			AddAll( ZGModAssets.MaleCoughs );
			AddAll( ZGModAssets.DistantCracks );
			coreQueue.Add( "mount://gmod/sound/cracks/distant/dist_crack_9.ogg.vsnd" );
			for ( int i = 12; i <= 17; i++ ) coreQueue.Add( $"mount://gmod/sound/cracks/distant/dist_crack_{i}.ogg.vsnd" );
			AddAll( ZGModAssets.RifleSpins );
			AddAll( ZGModAssets.ConfirmSpins );
			AddAll( ZGModAssets.ClothesFoley );
			AddAll( ZGModAssets.FallFoley );
			for ( int i = 7; i <= 9; i++ ) coreQueue.Add( $"mount://gmod/sound/player/falling_foley/fall_foley{i}.wav.vsnd" );
			AddAll( ZGModAssets.Ricochets );
			AddAll( ZGModAssets.HeadExplodes );
			AddAll( ZGModAssets.BloodDrips );
			AddAll( ZGModAssets.LightCracks );
			AddAll( ZGModAssets.MedCracks );
			AddAll( ZGModAssets.HeavyCracks );
			for ( int i = 7; i <= 9; i++ )
			{
				coreQueue.Add( $"mount://gmod/sound/cracks/light/light_crack_0{i}.ogg.vsnd" );
				coreQueue.Add( $"mount://gmod/sound/cracks/medium/med_crack_0{i}.ogg.vsnd" );
				coreQueue.Add( $"mount://gmod/sound/cracks/heavy/heav_crack_0{i}.ogg.vsnd" );
			}
			coreQueue.Add( ZGModAssets.SndPsycho );
			coreQueue.Add( ZGModAssets.SndShining );
			coreQueue.Add( ZGModAssets.SndDisaster );
			coreQueue.Add( ZGModAssets.SndPanic );
			coreQueue.Add( ZGModAssets.SndWildWest );
			coreQueue.Add( ZGModAssets.SndHl2Mode );
			coreQueue.Add( ZGModAssets.SndNeckSnap );
			coreQueue.Add( ZGModAssets.SndBreathNormal );
			coreQueue.Add( ZGModAssets.SndNvgToggle );
			coreQueue.Add( ZGModAssets.SndWarningBell );
			coreQueue.Add( ZGModAssets.SndDisguise );
			coreQueue.Add( ZGModAssets.SndApplyIron );
			coreQueue.Add( ZGModAssets.SndJihad );
			coreQueue.Add( ZGModAssets.SndDeathmatch );
			coreQueue.Add( ZGModAssets.SndCryStalker );
			coreQueue.Add( ZGModAssets.SndLurkerScream );
			coreQueue.Add( ZGModAssets.SndVomit );
			coreQueue.Add( ZGModAssets.SndNoradStart );
			coreQueue.Add( ZGModAssets.SndGlassShatter );
			AddAll( ZGModAssets.SlugcatWaw );
			AddAll( MosinShootSounds );
			coreQueue.Add( "mount://gmod/sound/rifle_win1892/win1892_fire_01.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zcitysnd/sound/weapons/firearms/hndg_colt1911/colt_1911_fire1.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/shoot/shot1.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/grenades/grenade_flash_start_indoor_distant.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/grenades/grenade_flash_start_outdoor_distant.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/blood_drop_metal.mp3.vsnd" );
			for ( int i = 1; i <= 4; i++ ) coreQueue.Add( $"mount://gmod/sound/zcitysnd/real_sonar/tinnitus{i}.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zcity/other/runwind.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zcity/other/fallstatic.wav.vsnd" );
			for ( int i = 1; i <= 8; i++ ) coreQueue.Add( $"mount://gmod/sound/radio/voip_end_transmit_beep_0{i}.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/radiotune.mp3.vsnd" );
			for ( int i = 1; i <= 10; i++ ) coreQueue.Add( $"mount://gmod/sound/radiorandom/radio{i}.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/pain_beat.ogg.vsnd" );
			for ( int i = 1; i <= 5; i++ ) coreQueue.Add( $"mount://gmod/sound/zcitysnd/real_sonar/brainhemorrhagestage{i}.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zbattle/furry/conversion/assimilation_noise3.ogg.vsnd" );
			for ( int i = 1; i <= 6; i++ )
			{
				coreQueue.Add( $"mount://gmod/sound/weapons/universal/uni_ads_in_0{i}.wav.vsnd" );
				coreQueue.Add( $"mount://gmod/sound/weapons/universal/uni_crawl_l_0{i}.wav.vsnd" );
				coreQueue.Add( $"mount://gmod/sound/weapons/universal/uni_crawl_r_0{i}.wav.vsnd" );
			}
			coreQueue.Add( "mount://gmod/sound/weapons/universal/uni_ads_out_01.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) coreQueue.Add( $"mount://gmod/sound/weapons/zmirli/shared/foley_light{i}.wav.vsnd" );
			for ( int i = 1; i <= 9; i++ ) coreQueue.Add( $"mount://gmod/sound/weapons/bullets/fx/subsonic_0{i}.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ ) coreQueue.Add( $"mount://gmod/sound/tape_friction{i}.mp3.vsnd" );
			for ( int i = 1; i <= 7; i++ ) coreQueue.Add( $"mount://gmod/sound/physics/body/body_medium_impact_soft{i}.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/pwb2/weapons/p90/cloth3.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/pwb2/weapons/matebahomeprotection/mateba_cloth.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/ump45/ump45_fireselect.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/draw_rifle.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/draw_pistol.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/draw_hmg.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/holster_rifle.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/holster_pistol.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/hmg_holster.mp3.vsnd" );
			coreQueue.Add( "mount://gmod/sound/homigrad/weapons/pistols/sil.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/m4a1/m4a1_suppressed_fp.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/m4a1/m4a1_dist.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/zcitysnd/sound/weapons/m14/handling/m14_empty.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/snd_jack_hmcd_ammotake.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/357/357_spin1.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/357/357_reload1.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/357/357_reload3.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/usp_match/usp_match_magin.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/usp_match/usp_match_magout.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/shotgun/shotgun_cock.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/weapons/smg1/smg1_reload.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/items/flashlight1.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/common/talk.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/snd_jack_peep.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/shitty/tap_depress.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/shitty/tap_release.wav.vsnd" );
			coreQueue.Add( "mount://gmod/sound/shitty/tap-resonant.wav.vsnd" );
			for ( int i = 1; i <= 5; i++ )
			{
				coreQueue.Add( $"mount://gmod/sound/zcity/shells/shell_39mm_default_{i}.mp3.vsnd" );
				coreQueue.Add( $"mount://gmod/sound/zcity/shells/shell_12ga_default_{i}.mp3.vsnd" );
			}

			const int batchSize = 24;
			int queued = 0;
			foreach ( var path in coreQueue )
			{
				if ( gen != IndexGeneration ) return;
				var resolved = ResolvePath( path );
				if ( string.IsNullOrEmpty( resolved ) ) continue;
				var key = SoundCacheKey( resolved );
				if ( SoundCache.ContainsKey( key ) || SoundFailed.Contains( key ) ) continue;
				PreloadSound( path );
				if ( ++queued >= batchSize )
				{
					queued = 0;
					await GameTask.Delay( 15 );
				}
			}

			if ( gen == IndexGeneration )
				_ = PreloadSecondaryAudioAsync( gen );
		}
		catch { }
	}

	private static void RebuildIndex( bool includeExternalMounts = true )
	{
		BundledPaths.Clear();
		BundledModelCount = 0;
		IsPackBundled = false;
		KnownPaths.Clear();
		ResolvedPathCache.Clear();
		ModelFailed.Clear();
		SoundFailed.Clear();
		CalibratedWeaponMatCache.Clear();
		ClampedPhongMatCache.Clear();
		_fallbackDarkGlass = null;
		_clearOpticGlass = null;
		_glockBodyMat = null;
		_ballisticMaskMat = null;
		_kevlarVestMat = null;
		_barneyHelmetMat = null;
		_cachedMaps = null;

		IndexBundledPack();

		bool gm = false;
		if ( includeExternalMounts )
		{
			IndexMount( "gmod", out gm );
			IndexMount( "css", out bool cs ); IsCssMounted = cs;
			IndexMount( "hl2", out bool hl ); IsHl2Mounted = hl;
		}
		else
		{
			IsCssMounted = false;
			IsHl2Mounted = false;
		}
		IsGModMounted = gm || IsPackBundled;

		// Detect which prefix holds Z-City Content (bundled Workshop pack, official hardlinked GMA, or extracted addon folder)
		if ( IsPackBundled && !gm )
		{
			ActiveGModPrefix = "zcity_pack/";
		}
		else
		{
			foreach ( var pref in GModCandidatePrefixes )
			{
				if ( KnownPaths.Contains( pref + "models/bandages.mdl.vmdl" ) )
				{
					ActiveGModPrefix = pref;
					break;
				}
			}
		}

		int count = 0;
		foreach ( var kv in ZGModAssets.Weapons )
		{
			if ( !string.IsNullOrEmpty( ResolvePathInternal( kv.Value.Model ) ) ) count++;
		}
		ResolvedModelCount = count;
		IndexGeneration++;
	}

	/// <summary>
	/// Indexes natively bundled s&amp;box assets inside Assets/zcity_pack/ from FileSystem.Mounted.
	/// Works identically in Editor and published Steam Workshop builds with zero external Steam mounts.
	/// </summary>
	private static void IndexBundledPack()
	{
		try
		{
			var fs = FileSystem.Mounted;
			if ( fs is null || !fs.DirectoryExists( "zcity_pack" ) ) return;

			foreach ( var raw in fs.FindFile( "zcity_pack", "*", true ) )
			{
				if ( string.IsNullOrEmpty( raw ) ) continue;
				var p = raw.Replace( '\\', '/' ).TrimStart( '/' );
				if ( !p.StartsWith( "zcity_pack/", StringComparison.OrdinalIgnoreCase ) )
					p = "zcity_pack/" + p;

				// Ignore metadata, intermediate DMX/GLB sources, and internal generated texture sub-resources
				if ( p.EndsWith( ".meta", StringComparison.OrdinalIgnoreCase )
					|| p.EndsWith( ".dmx", StringComparison.OrdinalIgnoreCase )
					|| p.EndsWith( ".glb", StringComparison.OrdinalIgnoreCase )
					|| p.Contains( ".generated.", StringComparison.OrdinalIgnoreCase ) )
					continue;

				if ( p.EndsWith( ".vmdl_c", StringComparison.OrdinalIgnoreCase ) )
				{
					var assetPath = p.Substring( 0, p.Length - 2 );
					if ( BundledPaths.Add( assetPath ) ) BundledModelCount++;
				}
				else if ( p.EndsWith( ".vmat_c", StringComparison.OrdinalIgnoreCase )
					|| p.EndsWith( ".vsnd_c", StringComparison.OrdinalIgnoreCase )
					|| p.EndsWith( ".vtex_c", StringComparison.OrdinalIgnoreCase )
					|| p.EndsWith( ".png_c", StringComparison.OrdinalIgnoreCase ) )
				{
					BundledPaths.Add( p.Substring( 0, p.Length - 2 ) );
				}
				else if ( p.EndsWith( ".png", StringComparison.OrdinalIgnoreCase ) )
				{
					BundledPaths.Add( p );
				}
			}

			IsPackBundled = BundledPaths.Contains( "zcity_pack/models/bandages.vmdl" ) || BundledModelCount >= 50;
		}
		catch { }
	}

	private static void EnsureIndexed()
	{
		if ( BundledPaths.Count > 0 || KnownPaths.Count > 0 ) return;
		// s&box hotload or play-mode transitions can wipe static fields (BundledPaths, KnownPaths, IsInitialized, _initStarted)
		// while keeping FileSystem.Mounted / native SourceEngine mounts alive — recover bundled index immediately (<0.1s)
		// without touching the 303k-file external GMod mount when zcity_pack/ is bundled.
		bool hasBundled = false;
		try { hasBundled = FileSystem.Mounted?.DirectoryExists( "zcity_pack" ) == true; } catch { }
		if ( hasBundled )
		{
			RebuildIndex( includeExternalMounts: false );
			if ( IsPackBundled )
			{
				IsInitialized = true;
				_initStarted = true;
				return;
			}
		}
		var g = Sandbox.Mounting.Directory.Get( "gmod" );
		var c = Sandbox.Mounting.Directory.Get( "css" );
		var h = Sandbox.Mounting.Directory.Get( "hl2" );
		if ( (g?.IsMounted ?? false) || (c?.IsMounted ?? false) || (h?.IsMounted ?? false) )
		{
			RebuildIndex( includeExternalMounts: true );
			_externalMountsLoaded = true;
			IsInitialized = true;
			_initStarted = true;
		}
	}

	private static async Task TryMountAsync( string ident )
	{
		try
		{
			var existing = Sandbox.Mounting.Directory.Get( ident );
			if ( existing is not null && existing.IsMounted ) return;
			var t = Sandbox.Mounting.Directory.Mount( ident );
			if ( t is not null ) await t;
		}
		catch { }
	}

	private static void IndexMount( string ident, out bool mounted )
	{
		mounted = false;
		try
		{
			var m = Sandbox.Mounting.Directory.Get( ident );
			if ( m is null || !m.IsMounted ) return;
			mounted = true;
			foreach ( var r in m.Resources )
			{
				if ( !string.IsNullOrEmpty( r.Path ) )
					KnownPaths.Add( r.Path );
			}
		}
		catch { }
	}

	/// <summary>
	/// Resolves a canonical mount:// path (e.g. mount://gmod/models/bandages.mdl.vmdl) against the active mounts.
	/// Returns null if the resource is not mounted.
	/// </summary>
	public static string ResolvePath( string canonical )
	{
		if ( string.IsNullOrEmpty( canonical ) ) return null;
		EnsureIndexed();
		return ResolvePathInternal( canonical );
	}

	private static string ResolvePathInternal( string canonical )
	{
		if ( string.IsNullOrWhiteSpace( canonical ) ) return null;
		canonical = canonical.Trim().Replace( '\\', '/' );
		// s&box Source1 mount indexes audio files with a trailing .vsnd suffix
		if ( canonical.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase )
			|| canonical.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase )
			|| canonical.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase ) )
		{
			canonical += ".vsnd";
		}
		// Redirect corrupted GMod Workshop WAVs (weapons/melee/blunt_light1..8.wav have trailing NUL/garbage past RIFF size
		// that crash s&box's WAV parser with Invalid WAV file format) to verified clean 16-bit PCM blunt_heavy1..6.wav.
		int bluntIdx = canonical.IndexOf( "weapons/melee/blunt_light", StringComparison.OrdinalIgnoreCase );
		if ( bluntIdx >= 0 )
		{
			int digitPos = bluntIdx + "weapons/melee/blunt_light".Length;
			int n = digitPos < canonical.Length && canonical[digitPos] >= '1' && canonical[digitPos] <= '9'
				? canonical[digitPos] - '0'
				: 1;
			canonical = $"mount://gmod/sound/weapons/melee/blunt_heavy{((n - 1) % 6) + 1}.wav.vsnd";
		}
		// Redirect 4-bit MS-ADPCM military water wading WAVs (wade5..8.wav, fmtTag=2) to verified 16-bit PCM wade1..4.wav
		int milWadeIdx = canonical.IndexOf( "zcitysnd/player/footsteps_military/wade", StringComparison.OrdinalIgnoreCase );
		if ( milWadeIdx >= 0 )
		{
			int digitPos = milWadeIdx + "zcitysnd/player/footsteps_military/wade".Length;
			if ( digitPos < canonical.Length && canonical[digitPos] >= '5' && canonical[digitPos] <= '8' )
			{
				int n = canonical[digitPos] - '0';
				canonical = $"mount://gmod/sound/zcitysnd/player/footsteps_military/wade{((n - 1) % 4) + 1}.wav.vsnd";
			}
		}
		if ( ResolvedPathCache.TryGetValue( canonical, out var cached ) ) return cached;

		// Prefer natively bundled Workshop assets in Assets/zcity_pack/ FIRST (zero external Steam mount dependency)
		string found = TryResolveBundledPath( canonical );
		if ( found is not null )
		{
			// already resolved from zcity_pack/
		}
		else if ( KnownPaths.Contains( canonical ) )
		{
			found = canonical;
		}
		else if ( canonical.StartsWith( "mount://gmod/", StringComparison.OrdinalIgnoreCase ) )
		{
			var rel = canonical.Substring( "mount://gmod/".Length );
			foreach ( var pref in GModCandidatePrefixes )
			{
				var cand = pref + rel;
				if ( KnownPaths.Contains( cand ) ) { found = cand; break; }
			}
			// Also check stripped zcitysnd/sound/ alias used by several Z-City SWEPs
			string altRel = null;
			if ( found is null && rel.StartsWith( "sound/zcitysnd/sound/", StringComparison.OrdinalIgnoreCase ) )
			{
				altRel = "sound/" + rel.Substring( "sound/zcitysnd/sound/".Length );
				foreach ( var pref in GModCandidatePrefixes )
				{
					var cand = pref + altRel;
					if ( KnownPaths.Contains( cand ) ) { found = cand; break; }
				}
			}
			// Cross-mount hl2 / css fallback for stock Source sounds, models, and materials
			// (footsteps, physics, doors, buttons, ar2_grenade, crossbow_bolt, pot02a, grub_nugget_small, HL2 melee props, models/flesh.vmt)
			if ( found is null && (rel.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase )
				|| rel.StartsWith( "models/", StringComparison.OrdinalIgnoreCase )
				|| rel.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase )) )
			{
				var hl2Cand = "mount://hl2/" + rel;
				if ( KnownPaths.Contains( hl2Cand ) ) found = hl2Cand;
				else
				{
					var cssCand = "mount://css/" + rel;
					if ( KnownPaths.Contains( cssCand ) ) found = cssCand;
					else if ( altRel is not null )
					{
						var hl2Alt = "mount://hl2/" + altRel;
						if ( KnownPaths.Contains( hl2Alt ) ) found = hl2Alt;
						else
						{
							var cssAlt = "mount://css/" + altRel;
							if ( KnownPaths.Contains( cssAlt ) ) found = cssAlt;
						}
					}
				}
			}
		}
		else if ( canonical.StartsWith( "mount://css/", StringComparison.OrdinalIgnoreCase ) )
		{
			var rel = canonical.Substring( "mount://css/".Length );
			if ( rel.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase )
				|| rel.StartsWith( "models/", StringComparison.OrdinalIgnoreCase )
				|| rel.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) )
			{
				var hl2Cand = "mount://hl2/" + rel;
				if ( KnownPaths.Contains( hl2Cand ) ) found = hl2Cand;
				else
				{
					foreach ( var pref in GModCandidatePrefixes )
					{
						var cand = pref + rel;
						if ( KnownPaths.Contains( cand ) ) { found = cand; break; }
					}
				}
			}
		}
		else if ( canonical.StartsWith( "mount://hl2/", StringComparison.OrdinalIgnoreCase ) )
		{
			var rel = canonical.Substring( "mount://hl2/".Length );
			if ( rel.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase )
				|| rel.StartsWith( "models/", StringComparison.OrdinalIgnoreCase )
				|| rel.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) )
			{
				var cssCand = "mount://css/" + rel;
				if ( KnownPaths.Contains( cssCand ) ) found = cssCand;
				else
				{
					foreach ( var pref in GModCandidatePrefixes )
					{
						var cand = pref + rel;
						if ( KnownPaths.Contains( cand ) ) { found = cand; break; }
					}
				}
			}
		}

		// Source1 SoundScript fallback (e.g. "Flesh.ImpactHard", "SolidMetal.ImpactSoft", "Mosin-Nagant_Shoot",
		// or "mount://gmod/sound/SolidMetal.ImpactSoft") so even direct ResolvePath/PreloadSound calls never fail silently.
		if ( found is null )
		{
			string scriptKey = canonical;
			if ( scriptKey.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
			{
				int idx = scriptKey.IndexOf( "/sound/", StringComparison.OrdinalIgnoreCase );
				if ( idx >= 0 ) scriptKey = scriptKey.Substring( idx + "/sound/".Length );
			}
			else if ( scriptKey.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) )
			{
				scriptKey = scriptKey.Substring( "sound/".Length );
			}
			if ( scriptKey.EndsWith( ".vsnd", StringComparison.OrdinalIgnoreCase ) )
				scriptKey = scriptKey.Substring( 0, scriptKey.Length - ".vsnd".Length );

			if ( SoundScriptTable.TryGetValue( scriptKey, out var scriptCandidates ) )
			{
				foreach ( var cand in scriptCandidates )
				{
					var r = ResolvePathInternal( cand );
					if ( !string.IsNullOrEmpty( r ) ) { found = r; break; }
				}
			}
		}

		// Only cache once initialization finished (before init, mount may still be loading)
		if ( IsInitialized || found is not null )
			ResolvedPathCache[canonical] = found;
		return found;
	}

	/// <summary>
	/// Maps a canonical mount://gmod|hl2|css/ or relative Source 1 path to its natively bundled asset under zcity_pack/.
	/// Models: .mdl.vmdl / .mdl -> .vmdl; Materials: .vmt.vmat / .vmt -> .vmat;
	/// Textures: .vtf.vtex / .png.vtex / .vtex / .vtf / .png -> .png (fallback .vtex);
	/// Sounds: .wav.vsnd / .mp3.vsnd / .ogg.vsnd / .wav / .mp3 / .ogg -> .vsnd.
	/// </summary>
	private static string TryResolveBundledPath( string canonical )
	{
		if ( BundledPaths.Count == 0 || string.IsNullOrEmpty( canonical ) ) return null;
		if ( canonical.StartsWith( "zcity_pack/", StringComparison.OrdinalIgnoreCase ) && BundledPaths.Contains( canonical ) )
			return canonical;

		string rel = canonical;
		if ( rel.StartsWith( "mount://gmod/addons/", StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var pref in GModCandidatePrefixes )
			{
				if ( pref.Length > "mount://gmod/".Length && rel.StartsWith( pref, StringComparison.OrdinalIgnoreCase ) )
				{
					rel = rel.Substring( pref.Length );
					break;
				}
			}
		}
		else if ( rel.StartsWith( "mount://gmod/", StringComparison.OrdinalIgnoreCase ) )
			rel = rel.Substring( "mount://gmod/".Length );
		else if ( rel.StartsWith( "mount://hl2/", StringComparison.OrdinalIgnoreCase ) )
			rel = rel.Substring( "mount://hl2/".Length );
		else if ( rel.StartsWith( "mount://css/", StringComparison.OrdinalIgnoreCase ) )
			rel = rel.Substring( "mount://css/".Length );
		else if ( rel.StartsWith( "zcity_pack/", StringComparison.OrdinalIgnoreCase ) )
			rel = rel.Substring( "zcity_pack/".Length );
		else if ( rel.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
			return null;

		rel = rel.TrimStart( '/' );
		if ( string.IsNullOrEmpty( rel ) ) return null;

		static string MatchRel( string r )
		{
			// Models (.mdl.vmdl / .mdl / .vmdl -> zcity_pack/...vmdl)
			if ( r.EndsWith( ".mdl.vmdl", StringComparison.OrdinalIgnoreCase ) )
			{
				var cand = "zcity_pack/" + r.Substring( 0, r.Length - 9 ) + ".vmdl";
				if ( BundledPaths.Contains( cand ) ) return cand;
			}
			else if ( r.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) )
			{
				var cand = "zcity_pack/" + r.Substring( 0, r.Length - 4 ) + ".vmdl";
				if ( BundledPaths.Contains( cand ) ) return cand;
			}
			else if ( r.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) )
			{
				var cand = "zcity_pack/" + r;
				if ( BundledPaths.Contains( cand ) ) return cand;
			}

			// Materials (.vmt.vmat / .vmt / .vmat -> zcity_pack/...vmat)
			if ( r.EndsWith( ".vmt.vmat", StringComparison.OrdinalIgnoreCase ) )
			{
				var cand = "zcity_pack/" + r.Substring( 0, r.Length - 9 ) + ".vmat";
				if ( BundledPaths.Contains( cand ) ) return cand;
			}
			else if ( r.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) )
			{
				var cand = "zcity_pack/" + r.Substring( 0, r.Length - 4 ) + ".vmat";
				if ( BundledPaths.Contains( cand ) ) return cand;
			}
			else if ( r.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) )
			{
				var cand = "zcity_pack/" + r;
				if ( BundledPaths.Contains( cand ) ) return cand;
			}

			// Textures (.vtf.vtex / .png.vtex / .vtex / .vtf / .png -> zcity_pack/...png or .vtex)
			string texStem = null;
			if ( r.EndsWith( ".vtf.vtex", StringComparison.OrdinalIgnoreCase ) || r.EndsWith( ".png.vtex", StringComparison.OrdinalIgnoreCase ) )
				texStem = r.Substring( 0, r.Length - 9 );
			else if ( r.EndsWith( ".vtex", StringComparison.OrdinalIgnoreCase ) )
				texStem = r.Substring( 0, r.Length - 5 );
			else if ( r.EndsWith( ".vtf", StringComparison.OrdinalIgnoreCase ) || r.EndsWith( ".png", StringComparison.OrdinalIgnoreCase ) )
				texStem = r.Substring( 0, r.Length - 4 );
			if ( texStem is not null )
			{
				var pngCand = "zcity_pack/" + texStem + ".png";
				if ( BundledPaths.Contains( pngCand ) ) return pngCand;
				var vtexCand = "zcity_pack/" + texStem + ".vtex";
				if ( BundledPaths.Contains( vtexCand ) ) return vtexCand;
			}

			// Sounds (.wav.vsnd / .mp3.vsnd / .ogg.vsnd / .wav / .mp3 / .ogg / .vsnd -> zcity_pack/...vsnd)
			string sndStem = null;
			if ( r.EndsWith( ".wav.vsnd", StringComparison.OrdinalIgnoreCase )
				|| r.EndsWith( ".mp3.vsnd", StringComparison.OrdinalIgnoreCase )
				|| r.EndsWith( ".ogg.vsnd", StringComparison.OrdinalIgnoreCase ) )
				sndStem = r.Substring( 0, r.Length - 9 );
			else if ( r.EndsWith( ".vsnd", StringComparison.OrdinalIgnoreCase ) )
				sndStem = r.Substring( 0, r.Length - 5 );
			else if ( r.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase )
				|| r.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase )
				|| r.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase ) )
				sndStem = r.Substring( 0, r.Length - 4 );
			if ( sndStem is not null )
			{
				var vsndCand = "zcity_pack/" + sndStem + ".vsnd";
				if ( BundledPaths.Contains( vsndCand ) ) return vsndCand;
			}

			return null;
		}

		var hit = MatchRel( rel );
		if ( hit is not null ) return hit;

		// Stripped zcitysnd/sound/ alias used by several Z-City SWEPs
		if ( rel.StartsWith( "sound/zcitysnd/sound/", StringComparison.OrdinalIgnoreCase ) )
			return MatchRel( "sound/" + rel.Substring( "sound/zcitysnd/sound/".Length ) );

		return null;
	}

	public static ZGModWeaponAsset GetWeaponAsset( string weaponId )
	{
		if ( string.IsNullOrEmpty( weaponId ) ) return null;
		return ZGModAssets.Weapons.TryGetValue( weaponId, out var a ) ? a : null;
	}

	public static ZGModArmorAsset GetArmorAsset( string armorId )
	{
		if ( string.IsNullOrEmpty( armorId ) ) return null;
		return ZGModAssets.Armor.TryGetValue( armorId, out var a ) ? a : null;
	}

	public static string ResolveWeaponModelPath( string weaponId )
	{
		var a = GetWeaponAsset( weaponId );
		return a is null ? null : ResolvePath( a.Model );
	}

	public static string ResolveWeaponDropModelPath( string weaponId )
	{
		var a = GetWeaponAsset( weaponId );
		if ( a is null ) return null;
		return ResolvePath( a.DropModel ) ?? ResolvePath( a.Model );
	}

	public static Material ResolveMaterial( string canonical )
	{
		var p = ResolvePath( canonical );
		if ( string.IsNullOrEmpty( p ) ) return null;
		try
		{
			var m = Material.Load( p );
			if ( m is not null && !(m.Name?.Contains( "error", StringComparison.OrdinalIgnoreCase ) ?? false) )
				return m;
		}
		catch { }
		return null;
	}

	/// <summary>Resets all bodygroup parts on a renderer back to choice 0 before applying a new bodygroup string.</summary>
	public static void ResetBodyGroups( ModelRenderer mr )
	{
		if ( !mr.IsValid() || mr.Model is null ) return;
		var parts = mr.Model.Parts?.All;
		if ( parts is null ) return;
		foreach ( var part in parts )
		{
			if ( part.Choices is not null && part.Choices.Count > 0 )
				mr.SetBodyGroup( part.Name, 0 );
		}
	}

	// Exact Source 1 bodypart index -> VMDL BodyGroup name map for zcity_pack models whose single-choice
	// Source 1 bodyparts (null) were omitted from VMDL BodyGroupList, preventing 1+ slot index shifts
	// on c_ur_ak, c_ud_m16, c_ur_m1911, c_ud_870, c_ks23, c_toz106, c_pl15, c_ud_m1014, c_ur_spas12, etc.
	private static readonly Dictionary<string, string[]> S1BodyGroupSlotMap = new( StringComparer.OrdinalIgnoreCase )
	{
		["models/arc9zcity_eft_shared/optics/scope_elcan_specter"] = [ null, "switch" ],
		["models/bloocobalt/l4d/items/w_eq_adrenaline"] = [ null, "wubububub", "use" ],
		["models/bloocobalt/l4d/items/w_eq_pills"] = [ null, "cap" ],
		["models/bshields/drgordon/weapons/h&k/h&k_mp5a3_30_round_9x19mm_magazine"] = [ null, "Bullets" ],
		["models/btk/nam_akmmag"] = [ null, "Magazine" ],
		["models/crusader/rainworld/scug"] = [ null, null, "Head Detail", "Tail Detail", "Fatter", null, null, null, null, null, null, null ],
		["models/crusader/rainworld/scugarti"] = [ null, null, "Head Detail", "Tail Detail", "Fatter", null, null, null, null, null, null, null ],
		["models/crusader/rainworld/scuggorm"] = [ null, null, "Head Detail", "Tail Detail", "Fatter", null, null, null, null, null, null, null ],
		["models/crusader/rainworld/scugriv"] = [ null, null, "Head Detail", "Tail Detail", "Fatter", null, null, null, null, null, null, null ],
		["models/crusader/rainworld/scugsaint"] = [ null, null, "Head Detail", "Tail Detail", "Fatter", null, null, null, null, null, null, null ],
		["models/distac/weapon/scotchanim"] = [ null, "govno" ],
		["models/draco/w_draco"] = [ null, "Magazine" ],
		["models/eradium/protogen_player"] = [ null, "Tail", "Dual Ears" ],
		["models/escape from tarkov/static/weapons/ags-30"] = [ null, "Cover" ],
		["models/escape from tarkov/static/weapons/magazine"] = [ null, "Belt" ],
		["models/fc5/weapons/handguns/m9"] = [ null, "RIS" ],
		["models/gang_ballas/gang_ballas_1"] = [ null, "cap", "body", "glasses", "mask", "arms", "arm_clock" ],
		["models/gang_groove/gang_1"] = [ null, "cap", "chain", "glasses", "mask", "arms", "arm_clock" ],
		["models/gfreakman/gordonf_highpoly"] = [ null, "HEV", "Ponytail", "Glasses" ],
		["models/joshzemlinsky/weapons/sof3_beretta_px4_mag"] = [ null, "Magazine" ],
		["models/kali/weapons/10rd m14 magazine"] = [ null, "Ammunition" ],
		["models/kord/kord_gun"] = [ null, "mag", "belt", null, null, "thing" ],
		["models/mmod/weapons/c_rpg"] = [ null, "hands" ],
		["models/player/police"] = [ null, "manhack" ],
		["models/player/zombie_classic"] = [ null, "headcrab1" ],
		["models/tec9/w_ab10"] = [ null, null, "mag" ],
		["models/tec9/w_tec9"] = [ null, null, null, "stock", "barrelext" ],
		["models/weapons/c_ins2_warface_bt_mp9"] = [ null, "Stock", null ],
		["models/weapons/w_m84"] = [ null, "spoon" ],
		["models/weapons/arc9/darsu_eft/c_ks23"] = [ null, "barrel", "handguard", "stock", "stock2", "mag", "ammo" ],
		["models/weapons/arc9/darsu_eft/c_pl15"] = [ null, "brl", "rec", "fs", "rs", "sil", "mag", "ammos" ],
		["models/weapons/arc9/darsu_eft/c_toz106"] = [ null, "mag", "mountdove", "mountrail", "stock", "stockstock", "grip", "patrons", "stockstockstock" ],
		["models/weapons/arc9/darsu_eft/mods/scope_all_valday_ps320"] = [ null, "switch" ],
		["models/weapons/arc9/darsu_eft/mods/scope_all_walther_mrs"] = [ null, "switch" ],
		["models/weapons/arccw/c_irifle"] = [ null, "core_in_barrel", "core_in_mag", "core_in_mag_clone" ],
		["models/weapons/arccw/c_ud_870"] = [ null, "1", "2", "3", "4", "5", "6", "7", "8" ],
		["models/weapons/arccw/c_ud_glock"] = [ "1", "2", "3", "4", null ],
		["models/weapons/arccw/c_ud_m1014"] = [ null, "1", "2", "3", "4", "5", "6" ],
		["models/weapons/arccw/c_ud_m16"] = [ null, "1", "2", "3", "4", "5", "6", "7", null, null, "10", "11", null ],
		["models/weapons/arccw/c_ud_mini14"] = [ null, "1", "2", "3", "4", "5", "6", "7" ],
		["models/weapons/arccw/c_ur_ak"] = [ null, "handguards", "magazine", "stock_adapt", "sights", "barrel_internal", "stocks", "barrels", "muzzles", "pistol_grips", "dust_covers", null, null, "adapter" ],
		["models/weapons/arccw/c_ur_dbs"] = [ null, "1", "2", "3", null ],
		["models/weapons/arccw/c_ur_m1911"] = [ "frame", "slide", null, "mag", "hammer", "trigger", "grip", "topmount", "tacmount", null ],
		["models/weapons/arccw/c_ur_spas12"] = [ null, "barrel", "4", "7", "7", null ],
		["models/weapons/tfa/zmirli/c_mac10"] = [ null, "Grip", "Supressor", "Stock", "Bullets" ],
		["models/weapons/tfa_ins2/c_cz75a"] = [ null, "External" ],
		["models/weapons/tfa_ins2/c_mwr_p90"] = [ null, "Magazine" ],
		["models/weapons/tfa_ins2/w_m67"] = [ null, "spoon" ],
		["models/weapons/tfa_ins2/w_rpg"] = [ null, "rocket" ],
		["models/weapons/tfa_nmrih/w_me_crowbar"] = [ null, "maglite" ],
		["models/weapons/tfa_nmrih/w_me_hatchet"] = [ null, "maglite" ],
		["models/weapons/tfa_nmrih/w_me_machete"] = [ null, "maglite" ],
		["models/weapons/tfa_nmrih/w_me_pipe_lead"] = [ null, "maglite" ],
		["models/weapons/zcity/c_mosin"] = [ null, "Belt", null ],
		["models/weapons/zcity/c_p22"] = [ null, "bullets" ],
		["models/weapons/zcity/v_mm60"] = [ null, "Belt" ],
		["models/zcity/f/female_01"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/f/female_02"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/f/female_03"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/f/female_04"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/f/female_06"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/f/female_07"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_01"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_02"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_03"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_04"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_05"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_06"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_07"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_08"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
		["models/zcity/m/male_09"] = [ "HEAD", "TORSO", "LEGS", "SHOES", "HANDS" ],
	};

	private static string NormalizeModelKeyForBodyGroups( string raw )
	{
		if ( string.IsNullOrEmpty( raw ) ) return "";
		var s = raw.Replace( '\\', '/' ).ToLowerInvariant();
		int mi = s.IndexOf( "models/", StringComparison.Ordinal );
		if ( mi >= 0 ) s = s[mi..];
		if ( s.EndsWith( ".vmdl_c", StringComparison.Ordinal ) ) s = s[..^7];
		else if ( s.EndsWith( ".vmdl", StringComparison.Ordinal ) ) s = s[..^5];
		if ( s.EndsWith( ".mdl", StringComparison.Ordinal ) ) s = s[..^4];
		return s;
	}

	private static int ParseBodyGroupChar( char c )
		=> c >= '0' && c <= '9' ? c - '0'
			: c >= 'a' && c <= 'z' ? 10 + (c - 'a')
			: c >= 'A' && c <= 'Z' ? 10 + (c - 'A') : 0;

	// Exact Source 1 choice index -> compacted VMDL choice index maps for models pruned below
	// Source 2's hard 64-bit MeshGroupMask limit (c_ur_ak: 83->49 slots, c_ud_m16: 74->39 slots).
	// Each int[] lists the kept original Source 1 choice indices in compacted VMDL choice order.
	private static readonly Dictionary<string, Dictionary<int, int[]>> S1CompactedChoiceMap = new( StringComparer.OrdinalIgnoreCase )
	{
		["models/weapons/arccw/c_ur_ak"] = new()
		{
			[1] = [ 0, 1, 2, 6, 7, 9, 10 ],          // handguards
			[2] = [ 0, 3, 5, 6, 9, 12 ],             // magazine
			[6] = [ 0, 3, 4, 5, 7, 8, 9, 12 ],       // stocks
			[7] = [ 0, 1, 4, 5, 7 ],                 // barrels
			[9] = [ 0, 1, 2, 4 ],                    // pistol_grips
			[13] = [ 0, 2 ],                         // adapter
		},
		["models/weapons/arccw/c_ud_m16"] = new()
		{
			[2] = [ 0, 1, 6, 7 ],                    // 2 (magazine)
			[4] = [ 0, 1, 2, 5 ],                    // 4 (barrel)
			[5] = [ 0, 1, 4, 5, 9 ],                 // 5 (handguard)
			[6] = [ 0, 1, 2, 3, 5 ],                 // 6 (front sight / gasblock)
			[7] = [ 0, 3, 7, 8, 12 ],                // 7 (stock)
			[10] = [ 0, 2 ],                         // 10 (clamp)
		},
	};

	/// <summary>
	/// Parses a GMod SetBodyGroups string (e.g. "07C000401210000") and applies each digit/letter index to the renderer's parts,
	/// compensating for single-choice Source 1 bodyparts omitted from bundled VMDL BodyGroupLists and 64-bit compacted choices.
	/// </summary>
	public static void ApplyBodyGroups( ModelRenderer mr, string bodyGroups )
	{
		if ( !mr.IsValid() || mr.Model is null || string.IsNullOrEmpty( bodyGroups ) ) return;
		var parts = mr.Model.Parts?.All;
		if ( parts is null || parts.Count == 0 ) return;

		string key = NormalizeModelKeyForBodyGroups( mr.Model.ResourcePath ?? mr.Model.Name );
		if ( S1BodyGroupSlotMap.TryGetValue( key, out var slots ) )
		{
			S1CompactedChoiceMap.TryGetValue( key, out var choiceRemaps );
			int partCursor = 0;
			int maxIdx = Math.Min( bodyGroups.Length, slots.Length );
			for ( int s1Idx = 0; s1Idx < maxIdx; s1Idx++ )
			{
				string slotName = slots[s1Idx];
				if ( slotName is null ) continue;
				int val = ParseBodyGroupChar( bodyGroups[s1Idx] );
				if ( choiceRemaps is not null && choiceRemaps.TryGetValue( s1Idx, out var kept ) )
				{
					int mapped = Array.IndexOf( kept, val );
					val = mapped >= 0 ? mapped : 0;
				}
				// Match by exact VMDL BodyGroup index when part counts match, otherwise find by name
				int targetIdx = -1;
				if ( partCursor < parts.Count && string.Equals( parts[partCursor].Name, slotName, StringComparison.OrdinalIgnoreCase ) )
				{
					targetIdx = partCursor;
				}
				else
				{
					for ( int pi = 0; pi < parts.Count; pi++ )
					{
						if ( string.Equals( parts[pi].Name, slotName, StringComparison.OrdinalIgnoreCase ) )
						{
							targetIdx = pi;
							break;
						}
					}
				}
				partCursor++;
				if ( targetIdx >= 0 && targetIdx < parts.Count )
				{
					var part = parts[targetIdx];
					if ( part.Choices is not null && val >= 0 && val < part.Choices.Count )
						mr.SetBodyGroup( targetIdx, val );
				}
			}
			return;
		}

		int idx = 0;
		foreach ( var part in parts )
		{
			if ( idx >= bodyGroups.Length ) break;
			int val = ParseBodyGroupChar( bodyGroups[idx++] );
			if ( part.Choices is not null && val >= 0 && val < part.Choices.Count )
				mr.SetBodyGroup( part.Name, val );
		}
	}

	/// <summary>
	/// Applies a Source 1 skin index cleanly to a ModelRenderer by resolving s&box's "Skin N" material group name.
	/// </summary>
	public static void ApplySkin( ModelRenderer mr, int skin )
	{
		if ( !mr.IsValid() || mr.Model is null ) return;
		if ( skin <= 0 )
		{
			if ( !string.IsNullOrEmpty( mr.MaterialGroup ) )
				mr.MaterialGroup = mr.Model.MaterialGroupCount > 0 ? (mr.Model.GetMaterialGroupName( 0 ) ?? "") : "";
			return;
		}
		string grp = skin < mr.Model.MaterialGroupCount
			? mr.Model.GetMaterialGroupName( skin )
			: null;
		mr.MaterialGroup = !string.IsNullOrEmpty( grp ) ? grp : skin.ToString();
	}

	private static Material _fallbackDarkGlass;
	private static Material _clearOpticGlass;
	private static Material _invisibleMat;
	private static Material _glockBodyMat;
	private static Material _ballisticMaskMat;
	private static Material _kevlarVestMat;
	private static Material _barneyHelmetMat;

	public static Material GetInvisibleMaterial()
	{
		if ( _invisibleMat is not null && _invisibleMat.IsValid ) return _invisibleMat;
		try
		{
			// Use built-in core translucent standard.shader material at 0 opacity (zero custom shader dependency,
			// avoids opaque yellow NODRAW texture from materials/tools/toolsnodraw.vmat on ModelRenderers).
			var baseTrans = Material.Load( "materials/dev/primary_white_trans.vmat" );
			if ( baseTrans is not null && baseTrans.IsValid )
			{
				var m = baseTrans.CreateCopy( "zcity_null_invis" );
				if ( m is not null && m.IsValid )
				{
					m.Set( "g_flOpacityScale", 0f );
					_invisibleMat = m;
					return _invisibleMat;
				}
			}
		}
		catch { }
		_invisibleMat = Material.Load( "materials/tools/toolsnodraw.vmat" );
		return _invisibleMat;
	}

	public static Material GetClampedMaterial( Material mat, bool isNet = false )
	{
		if ( isNet || mat is null || !mat.IsValid ) return mat;
		return ClampRunawayPhong( mat );
	}

	public static Material GetScopeGlassMaterial()
	{
		if ( _fallbackDarkGlass is not null && _fallbackDarkGlass.IsValid ) return _fallbackDarkGlass;
		var raw = ResolveMaterial( ZGModAssets.MatScopeGlass );
		_fallbackDarkGlass = (raw is not null ? ClampRunawayPhong( raw ) : null)
			?? Material.Load( "materials/dev/primary_black.vmat" )
			?? Material.Create( "zcity_glass", "simple_color" );
		return _fallbackDarkGlass;
	}

	public static Material GetClearOpticGlassMaterial()
	{
		if ( _clearOpticGlass is not null && _clearOpticGlass.IsValid ) return _clearOpticGlass;
		var raw = ResolveMaterial( "mount://gmod/materials/models/weapons/arc9/darsu_eft/mods/transparent_glass.vmt.vmat" )
			?? ResolveMaterial( ZGModAssets.MatScopeGlass );
		_clearOpticGlass = (raw is not null ? ClampRunawayPhong( raw ) : null)
			?? GetScopeGlassMaterial();
		return _clearOpticGlass;
	}

	public static void FixAttachmentMaterials( ModelRenderer mr ) => FixMissingMaterials( mr, true, isWeapon: true );

	private static bool IsEmbeddedArmMaterial( string n )
	{
		if ( string.IsNullOrEmpty( n ) ) return false;
		var s = n.Replace( '\\', '/' );
		int slash = s.LastIndexOf( '/' );
		string baseName = slash >= 0 ? s[(slash + 1)..] : s;
		return baseName.Equals( "sleeves", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "sleeves.", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "sleeve", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/sleeve", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "hands_color", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/v_hands", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "v_hands", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/v_hand/", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "v_hand_sheet", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/c_arms", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "c_arms", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "biker_gloves", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/gloves/", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "v_item_maglite", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_item_maglite", StringComparison.OrdinalIgnoreCase );
	}

	private static bool IsErrorMaterial( Material mat )
	{
		if ( mat is null || !mat.IsValid ) return true;
		var n = mat.Name ?? "";
		if ( n.Contains( "materials/error", StringComparison.OrdinalIgnoreCase ) || n.Equals( "error", StringComparison.OrdinalIgnoreCase ) )
			return true;
		var sh = mat.ShaderName ?? "";
		return sh.Contains( "error.shader", StringComparison.OrdinalIgnoreCase );
	}

	private static readonly string[] NonMetalWeaponTokens =
	[
		"error", "sleeves", "hands_color", "/v_hands", "v_hands", "/v_hand/", "v_hand_sheet", "biker_gloves", "_hands", "/hands", "glove", "skin", "flesh", "finger", "arm_",
		"wood", "oak", "walnut", "birch", "mahogany", "plywood", "plank", "furniture", "baseballbat", "bat_", "handle_w", "bakelite",
		"leather", "cloth", "fabric", "sling", "strap", "tape", "wrap", "cord", "rope", "_rag",
		"glass", "lens", "lense", "linza", "reticle", "eotech_l", "kobra_l", "arc9/rt", "huyhuy", "tritium", "glow", "crosshair", "screen", "decal", "sticker", "placeholder",
		"bullet", "shell", "ammo", "patron", "brass", "casing", "gold", "chrome", "silver", "nickel",
		"_tan", "olive", "_od", "_plum", "_red", "_green", "_white", "_orange", "_yellow", "banana", "desert", "snow", "blood", "rust", "slide_custom",
		"bandage", "medkit", "syringe", "morphine", "pill", "bottle", "molotov", "food", "drink", "paper", "money", "phone",
		"extinguisher", "nvg", "gpnvg", "grenade", "rgd5", "speedloader", "slam", "wire", "bugbait",
		"hatchet", "sledge", "fubar", "crowbar", "axe", "shovel", "broom", "crossbow"
	];

	private static bool IsNonMetalWeaponMaterial( string matName )
	{
		if ( string.IsNullOrEmpty( matName ) ) return true;
		if ( IsEmbeddedArmMaterial( matName ) ) return true;
		var s = matName.Replace( '\\', '/' );
		for ( int i = 0; i < NonMetalWeaponTokens.Length; i++ )
		{
			if ( s.Contains( NonMetalWeaponTokens[i], StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	private static bool IsKnownDarkNoPhongWeapon( string matName )
	{
		if ( string.IsNullOrEmpty( matName ) ) return false;
		var s = matName.Replace( '\\', '/' );
		return s.Contains( "w_m98b/scope-d", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "pm9v2/", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/px4/map", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/m60/", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/zoraki/", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/kordtext/", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_rif_ak47", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_smg_p90", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_snip_g3sg1", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_mach_m249", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_smg_ump45", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_smg_mp5", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_shot_xm1014", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "ld_akm_metal", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>
	/// Universal HDR Phong &amp; rim firefly clamp for ALL local (!isNet) Source 1 VertexLitGeneric materials
	/// (weapons, translucent *_m overlays, glass, bullets, skins, armor, flesh, and accessories).
	/// Clamps ONLY runaway Phong boost / Fresnel / albedo-boost / combined specular product (&lt;= 14x) and rim boost (&lt;= 2.2),
	/// NEVER touching albedo, envmap, or transparency.
	/// </summary>
	private static Material ClampRunawayPhong( Material orig )
	{
		if ( orig is null || !orig.IsValid || IsErrorMaterial( orig ) ) return orig;
		string name = orig.Name ?? "";
		if ( string.IsNullOrEmpty( name ) ) return orig;
		if ( ClampedPhongMatCache.TryGetValue( name, out var cached ) )
			return cached is not null && cached.IsValid ? cached : orig;

		string shader = orig.ShaderName ?? "";
		if ( !shader.Contains( "vertexlitgeneric", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "cloak", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "unlit", StringComparison.OrdinalIgnoreCase ) )
		{
			ClampedPhongMatCache[name] = orig;
			return orig;
		}

		float hasPhong = orig.GetVector4( "g_flSourcePhong" ).x;
		float rimBoost = orig.GetVector4( "g_flSourceRimBoost" ).x;
		bool hotRim = rimBoost > 2.2f;
		if ( hasPhong <= 0.5f && !hotRim )
		{
			ClampedPhongMatCache[name] = orig;
			return orig;
		}

		float rawPhongBoost = orig.GetVector4( "g_flSourcePhongBoost" ).x;
		float phongBoost = rawPhongBoost <= 0.0001f ? 1f : rawPhongBoost;
		Vector4 fresnel4 = orig.GetVector4( "g_vSourcePhongFresnelRanges" );
		Vector3 fresnel = new Vector3( fresnel4.x, fresnel4.y, fresnel4.z );
		float maxFresnel = MathF.Max( fresnel.x, MathF.Max( fresnel.y, fresnel.z ) );
		float phongAlbedoTint = orig.GetVector4( "g_flSourcePhongAlbedoTint" ).x;
		float phongAlbedoBoost = orig.GetVector4( "g_flSourcePhongAlbedoBoost" ).x;

		bool hotPhongBoost = hasPhong > 0.5f && phongBoost > 6.5f;
		bool hotFresnel = hasPhong > 0.5f && maxFresnel > 2.4f;
		bool hotAlbedoBoost = hasPhong > 0.5f && phongAlbedoBoost > 4.5f;

		float targetPb = hotPhongBoost ? 4.5f : phongBoost;
		float targetMaxFr = hotFresnel ? 2.20f : maxFresnel;
		float targetAb = hotAlbedoBoost ? 4.0f : phongAlbedoBoost;
		float effAb = (phongAlbedoTint > 0.5f && targetAb > 1f) ? targetAb : 1f;
		float effProd = hasPhong > 0.5f ? (targetPb * MathF.Max( 1f, targetMaxFr ) * effAb) : 0f;
		bool hotCombined = effProd > 14.0f;
		if ( hotCombined )
		{
			float scale = 14.0f / effProd;
			if ( effAb > 2.0f )
			{
				float abFactor = MathF.Max( 2.0f / effAb, MathF.Sqrt( scale ) );
				targetAb *= abFactor;
				scale /= abFactor;
			}
			targetPb = MathF.Max( 0.85f, targetPb * scale );
		}

		if ( !hotPhongBoost && !hotFresnel && !hotAlbedoBoost && !hotCombined && !hotRim )
		{
			ClampedPhongMatCache[name] = orig;
			return orig;
		}

		try
		{
			var copy = orig.CreateCopy( $"{name}_zphongclamp" );
			if ( copy is null || !copy.IsValid )
			{
				ClampedPhongMatCache[name] = orig;
				return orig;
			}
			if ( hotPhongBoost || (hotCombined && MathF.Abs( targetPb - phongBoost ) > 0.05f) )
				copy.Set( "g_flSourcePhongBoost", targetPb );
			if ( hotFresnel )
				copy.Set( "g_vSourcePhongFresnelRanges", fresnel * (2.20f / maxFresnel) );
			if ( hotAlbedoBoost || (hotCombined && effAb > 1f && MathF.Abs( targetAb - phongAlbedoBoost ) > 0.05f) )
				copy.Set( "g_flSourcePhongAlbedoBoost", targetAb );
			if ( hotRim )
				copy.Set( "g_flSourceRimBoost", 2.2f );

			ClampedPhongMatCache[name] = copy;
			return copy;
		}
		catch
		{
			ClampedPhongMatCache[name] = orig;
			return orig;
		}
	}

	/// <summary>
	/// Physically grounded calibration for Source 1 dark gunmetal VertexLitGeneric weapon materials.
	/// Source 1 dark gunmetal VMTs (e.g. v_416c, c_ur_mp5, c_akm_bw, c_sr25_eft, c_ud_deagle, mp7, sks, drivehammer) rely on DX9 gamma lighting,
	/// $halflambert, and $phongwarptexture (not implemented in s&box's Source1 mount) and often author crushed linear albedos
	/// (0.002-0.012) or starved Phong ($phongboost 0.01 / $phongfresnelranges [0.01 0.01 0.01]) + absent/over-exponentiated rim.
	/// Translucent, non-metal, and chromatic slots still run through ClampRunawayPhong() so HDR Phong fireflies never escape.
	/// NEVER touches Source 1 envmap scale or tint uniforms.
	/// </summary>
	private static Material GetCalibratedWeaponMaterial( Material orig )
	{
		if ( orig is null || !orig.IsValid || IsErrorMaterial( orig ) ) return orig;
		string name = orig.Name ?? "";
		if ( string.IsNullOrEmpty( name ) ) return orig;
		if ( CalibratedWeaponMatCache.TryGetValue( name, out var cached ) )
			return cached is not null && cached.IsValid ? cached : orig;

		// Only touch Source 1 VertexLitGeneric shaders (skip unlit, cloak, PBR, custom optic shaders)
		string shader = orig.ShaderName ?? "";
		if ( !shader.Contains( "vertexlitgeneric", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "cloak", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "unlit", StringComparison.OrdinalIgnoreCase ) )
		{
			CalibratedWeaponMatCache[name] = orig;
			return orig;
		}

		// Translucent/cutout/additive and non-metal slots skip albedo lift, but still run universal HDR Phong firefly clamp!
		// Exempt drivehammer (w_hammer.mdl): solid claw hammer erroneously authors "$alphatest" "1", crushing its steel head to #060606.
		bool isDriveHammer = name.Contains( "drivehammer", StringComparison.OrdinalIgnoreCase );
		if ( orig.GetFeature( "F_TRANSLUCENT" ) != 0
			|| (orig.GetFeature( "F_ALPHA_TEST" ) != 0 && !isDriveHammer)
			|| orig.GetFeature( "F_ADDITIVE_BLEND" ) != 0
			|| IsNonMetalWeaponMaterial( name ) )
		{
			var clamped = ClampRunawayPhong( orig );
			CalibratedWeaponMatCache[name] = clamped;
			return clamped;
		}

		float hasPhong = orig.GetVector4( "g_flSourcePhong" ).x;
		float selfIllum = orig.GetVector4( "g_flSourceSelfIllum" ).x;
		float blendTint = orig.GetVector4( "g_flSourceBlendTintByBaseAlpha" ).x;
		float blendOverBase = orig.GetVector4( "g_flSourceBlendTintColorOverBase" ).x;
		bool isSelfIllum = selfIllum > 0.05f;
		bool hasBlendTint = blendTint > 0.5f;

		// Read authored tint; NEVER coerce [0 0 0] -> One when $blendTintByBaseAlpha 1 is set (fixes AGS-30/optic13/Skorpion white blowout!)
		Vector4 tint4 = orig.GetVector4( "g_vSourceColorTint" );
		bool tintZero = tint4.x <= 0.001f && tint4.y <= 0.001f && tint4.z <= 0.001f;
		Vector3 curTint = (tintZero && !hasBlendTint) ? Vector3.One : new Vector3( tint4.x, tint4.y, tint4.z );
		float maxC = MathF.Max( curTint.x, MathF.Max( curTint.y, curTint.z ) );
		float minC = MathF.Min( curTint.x, MathF.Min( curTint.y, curTint.z ) );
		if ( maxC > 0.05f && (maxC - minC) / maxC > 0.16f )
		{
			var clamped = ClampRunawayPhong( orig );
			CalibratedWeaponMatCache[name] = clamped;
			return clamped;
		}
		float curLum = curTint.x * 0.2126f + curTint.y * 0.7152f + curTint.z * 0.0722f;

		// Gentle albedo rescue for dark opaque no-Phong ($phong 0) weapon VMTs (m98b scope-d, pm9, px4, m60, zoraki, kord, w_rif_ak47, CS:S w_* models)
		if ( hasPhong <= 0.5f )
		{
			float noPhongScale = 1f;
			if ( !hasBlendTint && !isSelfIllum && curLum < 1.35f )
			{
				var colorTexNp = orig.GetTexture( "g_tColor" ) ?? orig.FirstTexture;
				Color? avgNp = colorTexNp?.AverageColor;
				if ( avgNp.HasValue )
				{
					var c = avgNp.Value;
					float tMax = MathF.Max( c.r, MathF.Max( c.g, c.b ) );
					float tMin = MathF.Min( c.r, MathF.Min( c.g, c.b ) );
					bool chromaticTex = tMax > 0.04f && (tMax - tMin) / tMax > 0.26f;
					float effLum = (c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f) * curLum;
					if ( !chromaticTex && effLum < 0.022f )
						noPhongScale = Math.Clamp( 0.028f / MathF.Max( effLum, 0.006f ), 1f, 1.65f );
				}
				else if ( curLum >= 0.72f && curLum < 1.25f && IsKnownDarkNoPhongWeapon( name ) )
				{
					noPhongScale = 1.55f;
				}
			}

			if ( noPhongScale > 1.03f )
			{
				try
				{
					var copy = orig.CreateCopy( $"{name}_zgunmetal" );
					if ( copy is not null && copy.IsValid )
					{
						copy.Set( "g_vSourceColorTint", curTint * noPhongScale );
						CalibratedWeaponMatCache[name] = copy;
						return copy;
					}
				}
				catch { }
			}
			CalibratedWeaponMatCache[name] = orig;
			return orig;
		}

		// Read authored Phong & Rim parameters (respecting shader defaults when VMT omits a key)
		float rawPhongBoost = orig.GetVector4( "g_flSourcePhongBoost" ).x;
		float phongBoost = rawPhongBoost <= 0.0001f ? 1f : rawPhongBoost;
		Vector4 fresnel4 = orig.GetVector4( "g_vSourcePhongFresnelRanges" );
		Vector3 fresnel = new Vector3( fresnel4.x, fresnel4.y, fresnel4.z );
		float fresnelSum = fresnel.x + fresnel.y + fresnel.z;
		float maxFresnel = MathF.Max( fresnel.x, MathF.Max( fresnel.y, fresnel.z ) );
		bool brokenFresnel = fresnelSum < 0.25f;
		float effSpec = phongBoost * MathF.Max( fresnel.y, fresnel.z * 0.5f );
		bool starvedPhong = brokenFresnel || effSpec < 0.65f || phongBoost < 0.35f;

		Vector4 phongTint4 = orig.GetVector4( "g_vSourcePhongTint" );
		bool hasPhongTint = phongTint4.x > 0.001f || phongTint4.y > 0.001f || phongTint4.z > 0.001f;
		float phongAlbedoTint = orig.GetVector4( "g_flSourcePhongAlbedoTint" ).x;
		float phongAlbedoBoost = orig.GetVector4( "g_flSourcePhongAlbedoBoost" ).x;
		bool crushedAlbedoPhong = !hasPhongTint && phongAlbedoTint > 0.5f && phongAlbedoBoost < 3.5f;

		// Unconditional HDR firefly & rim clamp (including combined specular ceiling <= 14x and rim <= 2.2)
		bool hotPhongBoost = phongBoost > 6.5f;
		bool hotFresnel = maxFresnel > 2.4f;
		bool hotAlbedoBoost = phongAlbedoBoost > 4.5f;
		float rimExp = orig.GetVector4( "g_flSourceRimExponent" ).x;
		float rimBoost = orig.GetVector4( "g_flSourceRimBoost" ).x;
		bool hotRim = rimBoost > 2.2f;
		bool needsRim = !hotRim && (rimExp <= 0.01f || rimExp > 12f || rimBoost < 0.20f);

		// Albedo eligibility:
		// - Block $blendTintByBaseAlpha 1 when $color2 is [0 0 0] (AGS-30/optic13/Skorpion) or $blendTintColorOverBase > 0.05
		// - Allow non-zero darkened $blendTintByBaseAlpha steel (weapon_sks, c_ud_m16, c_ur_spas12, c_ur_dbs, c_ud_870, c_ud_mini14, cmag)
		// - Allow dark opaque $phong 1 weapon bodies with $selfillum 1 night-sight tritium dots (mp7/m9/cz75/fn45/usp/combinesniper/osipr)
		bool isDarkBlendTint = hasBlendTint && !tintZero && blendOverBase <= 0.05f && curLum >= 0.15f && curLum < 1.25f;
		bool canAdjustAlbedo = !hasBlendTint || isDarkBlendTint;

		// Compute target specular clamps (including combined specular ceiling <= 14x)
		bool adjustFresnel = brokenFresnel || hotFresnel;
		Vector3 targetFresnel = brokenFresnel
			? new Vector3( 0.25f, 0.65f, 1.60f )
			: (hotFresnel ? fresnel * (2.20f / maxFresnel) : fresnel);
		float targetMaxFr = MathF.Max( targetFresnel.x, MathF.Max( targetFresnel.y, targetFresnel.z ) );
		float effSpecAfterFresnel = phongBoost * MathF.Max( targetFresnel.y, targetFresnel.z * 0.5f );
		bool liftPhongBoost = starvedPhong && phongBoost < 1.25f && effSpecAfterFresnel < 1.15f;
		float targetPhongBoost = hotPhongBoost ? 4.5f : (liftPhongBoost ? 1.50f : phongBoost);
		float targetAlbedoBoost = (crushedAlbedoPhong || hotAlbedoBoost) ? 4.0f : phongAlbedoBoost;

		float effAb = (phongAlbedoTint > 0.5f && targetAlbedoBoost > 1f) ? targetAlbedoBoost : 1f;
		float effProd = targetPhongBoost * MathF.Max( 1f, targetMaxFr ) * effAb;
		bool hotCombined = effProd > 14.0f;
		if ( hotCombined )
		{
			float scale = 14.0f / effProd;
			if ( effAb > 2.0f )
			{
				float abFactor = MathF.Max( 2.0f / effAb, MathF.Sqrt( scale ) );
				targetAlbedoBoost *= abFactor;
				scale /= abFactor;
			}
			targetPhongBoost = MathF.Max( 0.85f, targetPhongBoost * scale );
		}
		bool runawaySpec = hotPhongBoost || hotFresnel || hotAlbedoBoost || hotCombined || hotRim;

		// Already author-boosted healthy gunmetal (e.g. spas12 fixedstock [2.2 2.2 2.2]) with sane specular -> leave untouched!
		if ( curLum >= 1.85f && !starvedPhong && !crushedAlbedoPhong && !runawaySpec )
		{
			CalibratedWeaponMatCache[name] = orig;
			return orig;
		}

		// Compute target albedo scale (prefer CPU-only compile-time Texture.AverageColor when present; never GPU-readback)
		float albedoScale = 1f;
		if ( isDriveHammer && curLum < 1.55f )
		{
			// drivehammer.vmt combines dark forged steel head + brown wooden handle in one diffuse atlas (chroma ~0.77, lum ~0.033);
			// gentle 1.65x lift + grazing rim rescues the pitch-black #060606 hammer head without washing out the handle.
			albedoScale = Math.Clamp( 1.65f / MathF.Max( curLum, 0.5f ), 1f, 1.65f );
		}
		else if ( canAdjustAlbedo && curLum < 1.85f )
		{
			var colorTex = orig.GetTexture( "g_tColor" ) ?? orig.FirstTexture;
			Color? avgCol = colorTex?.AverageColor;
			if ( isDarkBlendTint )
			{
				if ( avgCol.HasValue )
				{
					var c = avgCol.Value;
					float tMax = MathF.Max( c.r, MathF.Max( c.g, c.b ) );
					float tMin = MathF.Min( c.r, MathF.Min( c.g, c.b ) );
					bool chromaticTex = tMax > 0.04f && (tMax - tMin) / tMax > 0.26f;
					float effLum = (c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f) * curLum;
					float cap = curLum < 0.35f ? 0.022f : 0.018f;
					if ( !chromaticTex && effLum < cap )
					{
						float maxAllowed = MathF.Min( 2.2f, 1.95f / MathF.Max( curLum, 0.15f ) );
						albedoScale = Math.Clamp( 0.030f / MathF.Max( effLum, 0.005f ), 1f, MathF.Max( 1f, maxAllowed ) );
					}
				}
				else if ( curLum < 0.35f )
				{
					albedoScale = Math.Clamp( 0.44f / MathF.Max( curLum, 0.15f ), 1f, 2.2f );
				}
				else if ( starvedPhong || curLum <= 0.95f )
				{
					float maxAllowed = MathF.Min( 1.95f, 1.85f / MathF.Max( curLum, 0.35f ) );
					albedoScale = Math.Clamp( 1.70f, 1f, MathF.Max( 1f, maxAllowed ) );
				}
			}
			else if ( avgCol.HasValue )
			{
				var c = avgCol.Value;
				float tMax = MathF.Max( c.r, MathF.Max( c.g, c.b ) );
				float tMin = MathF.Min( c.r, MathF.Min( c.g, c.b ) );
				bool chromaticTex = tMax > 0.04f && (tMax - tMin) / tMax > 0.26f;
				float texLum = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
				float effLum = texLum * curLum;
				float lumCap = isSelfIllum ? 0.020f : 0.032f;
				float targetLum = isSelfIllum ? 0.030f : 0.034f;
				float maxScale = isSelfIllum ? 2.25f : 2.5f;
				if ( !chromaticTex && effLum < lumCap )
					albedoScale = Math.Clamp( targetLum / MathF.Max( effLum, 0.005f ), 1f, maxScale );
			}
			else if ( isSelfIllum )
			{
				if ( curLum >= 0.72f && curLum < 1.35f )
					albedoScale = Math.Clamp( 1.80f / curLum, 1f, 1.80f );
			}
			else if ( curLum >= 0.72f && curLum < 1.85f )
			{
				// Standard unboosted dark gunmetal VMT (e.g. 416c lin 0.012 -> ~0.027 = sRGB 46; akm/mp5/svd/sr25)
				float targetTint = starvedPhong ? 2.25f : 1.88f;
				albedoScale = Math.Clamp( targetTint / curLum, 1f, targetTint );
			}
			else if ( curLum >= 0.15f && curLum < 0.72f && starvedPhong )
			{
				// Darkened-tint + starved-phong slots (e.g. spas12 top receiver c2=0.4 pb=0.3, deagle_black c2=0.48 fr=0)
				albedoScale = 1.68f;
			}
		}

		bool adjustAlbedo = (isDriveHammer && albedoScale > 1.03f) || (canAdjustAlbedo && curLum < 1.85f && ((!hasBlendTint && tintZero) || albedoScale > 1.03f));
		bool adjustPhongBoost = liftPhongBoost || hotPhongBoost || (hotCombined && MathF.Abs( targetPhongBoost - phongBoost ) > 0.05f);
		bool adjustAlbedoBoost = crushedAlbedoPhong || hotAlbedoBoost || (hotCombined && effAb > 1f && MathF.Abs( targetAlbedoBoost - phongAlbedoBoost ) > 0.05f);
		bool adjustRim = hotRim || (isDriveHammer && rimBoost < 0.45f) || (needsRim && (starvedPhong || adjustAlbedo || crushedAlbedoPhong));

		if ( !adjustAlbedo && !adjustFresnel && !adjustPhongBoost && !adjustAlbedoBoost && !adjustRim )
		{
			CalibratedWeaponMatCache[name] = orig;
			return orig;
		}

		try
		{
			var copy = orig.CreateCopy( $"{name}_zgunmetal" );
			if ( copy is null || !copy.IsValid )
			{
				CalibratedWeaponMatCache[name] = orig;
				return orig;
			}

			if ( adjustAlbedo )
				copy.Set( "g_vSourceColorTint", curTint * albedoScale );

			if ( adjustFresnel )
				copy.Set( "g_vSourcePhongFresnelRanges", targetFresnel );

			if ( adjustPhongBoost )
				copy.Set( "g_flSourcePhongBoost", targetPhongBoost );

			if ( adjustAlbedoBoost )
				copy.Set( "g_flSourcePhongAlbedoBoost", targetAlbedoBoost );

			if ( hotRim )
			{
				copy.Set( "g_flSourceRimBoost", 2.2f );
			}
			else if ( adjustRim )
			{
				// model_lighting.hlsl: lighting.vSpecular += lighting.vIndirectDiffuse * (pow(1-facing, 4+exp) * saturate(normalZ) * boost)
				// Power 5.8 reserves rim strictly for grazing top bevels/rails (0.0009% straight-on, 0 in pitch darkness).
				copy.Set( "g_flSourceRimExponent", 1.8f );
				copy.Set( "g_flSourceRimBoost", starvedPhong ? 0.62f : 0.50f );
				copy.Set( "g_flSourceRimMask", 0f );
			}

			CalibratedWeaponMatCache[name] = copy;
			return copy;
		}
		catch
		{
			CalibratedWeaponMatCache[name] = orig;
			return orig;
		}
	}

	private static Material TryResolveWeaponFallback( string canonical, bool isWeapon, bool isNet )
	{
		var mat = ResolveMaterial( canonical );
		if ( mat is null ) return null;
		return (isWeapon && !isNet) ? GetCalibratedWeaponMaterial( mat ) : (!isNet ? ClampRunawayPhong( mat ) : mat);
	}

	/// <summary>
	/// Replaces any missing materials/error.vmat slots and broken-VTF existing VMTs across weapons, attachments, armor, and accessories
	/// with authentic Lua fallbacks or the model's body material (never assigning runtime CreateCopy to networked renderers).
	/// When replaceLenses is true, swaps opaque TFA/INS2/linza reflex lenses for clamped clear EFT glass and ARC9 RT
	/// placeholders for clamped dark scope glass. Runs universal HDR Phong &amp; rim firefly clamping on all local (!isNet) renderers
	/// (including active MaterialGroup Skin &gt; 0 slots via Model.GetMaterials), plus physically grounded gunmetal calibration on dark weapons.
	/// </summary>
	internal static bool IsNetworkedRenderer( ModelRenderer mr )
	{
		var go = mr?.GameObject;
		// GameObject.Network walks up Parent to NetworkRoot, so local NetworkMode.Never children
		// (ZWorldPickup VisualChild, Holstered_*, Armor_*, Acc_*) inherit parent Network.Active == true
		// even though they are strictly client-local and never network-serialized.
		return go is not null && go.NetworkMode != NetworkMode.Never && go.Network?.Active == true;
	}

	public static void FixMissingMaterials( ModelRenderer mr, bool replaceLenses = false, bool isWeapon = false, bool clearExistingOverrides = false )
	{
		if ( !mr.IsValid() || mr.Model is null ) return;
		if ( clearExistingOverrides ) mr.ClearMaterialOverrides();
		bool isNet = IsNetworkedRenderer( mr );
		// Clamp any whole-model MaterialOverride (e.g. models/flesh.vmt fr=[2 5 10] on stumps/gibs) on local renderers
		if ( !isNet && mr.MaterialOverride is not null && !IsErrorMaterial( mr.MaterialOverride ) )
		{
			var clampedOv = ClampRunawayPhong( mr.MaterialOverride );
			if ( clampedOv is not null && !ReferenceEquals( clampedOv, mr.MaterialOverride ) )
				mr.MaterialOverride = clampedOv;
		}

		string mdlName = (mr.Model.Name ?? mr.Model.ResourcePath ?? "").Replace( '\\', '/' );
		bool hasAltSkin = !string.IsNullOrEmpty( mr.MaterialGroup )
			&& !mr.MaterialGroup.Equals( "default", StringComparison.OrdinalIgnoreCase )
			&& !mr.MaterialGroup.Equals( "Skin 0", StringComparison.OrdinalIgnoreCase )
			&& !mr.MaterialGroup.Equals( "0", StringComparison.OrdinalIgnoreCase );

		bool isGlock = mdlName.Contains( "glock", StringComparison.OrdinalIgnoreCase );
		bool isBallisticMask = mdlName.Contains( "ballistic_mask", StringComparison.OrdinalIgnoreCase );
		bool isKevlarVest = mdlName.Contains( "jworld_equipment/kevlar", StringComparison.OrdinalIgnoreCase );
		bool isBarneyHelmet = mdlName.Contains( "barney_helmet", StringComparison.OrdinalIgnoreCase );
		bool isKnuckles = mdlName.Contains( "melee/knuckles", StringComparison.OrdinalIgnoreCase );
		bool isM98b = mdlName.Contains( "m98b", StringComparison.OrdinalIgnoreCase );
		bool isElcan = mdlName.Contains( "scope_elcan_specter", StringComparison.OrdinalIgnoreCase );
		bool isAcog = mdlName.Contains( "eft_scope_ta01", StringComparison.OrdinalIgnoreCase );
		bool isScotchAnim = mdlName.Contains( "scotchanim", StringComparison.OrdinalIgnoreCase );
		bool isTranqM9 = mdlName.Contains( "fc5/weapons/handguns/m9", StringComparison.OrdinalIgnoreCase );
		bool isGrapple = mdlName.Contains( "c_grappling_hook", StringComparison.OrdinalIgnoreCase );
		bool isShuriken = mdlName.Contains( "shuriken_small", StringComparison.OrdinalIgnoreCase );
		bool isBrowningHp = mdlName.Contains( "w_browninghp", StringComparison.OrdinalIgnoreCase );
		bool isAb10OrTec9 = mdlName.Contains( "w_ab10", StringComparison.OrdinalIgnoreCase ) || mdlName.Contains( "w_tec9", StringComparison.OrdinalIgnoreCase );
		bool isP22 = mdlName.Contains( "c_p22", StringComparison.OrdinalIgnoreCase );
		bool isPluviska = mdlName.Contains( "hgibs_spine", StringComparison.OrdinalIgnoreCase );
		bool isCrowbar2 = mdlName.Contains( "c_crowbar2", StringComparison.OrdinalIgnoreCase );
		bool isLizard = mdlName.Contains( "lizard", StringComparison.OrdinalIgnoreCase );

		int cnt = mr.Materials.Count;
		// Resolve the active MaterialGroup's materials when Skin > 0 so we clamp/calibrate the true Skin 1..N slots without clobbering back to Skin 0!
		List<Material> activeGroupMats = null;
		if ( hasAltSkin && cnt > 0 )
		{
			try
			{
				var seq = mr.Model.GetMaterials( mr.MaterialGroup );
				if ( seq is not null )
				{
					var list = new List<Material>( cnt );
					foreach ( var gm in seq ) list.Add( gm );
					if ( list.Count == cnt ) activeGroupMats = list;
				}
			}
			catch { }
		}

		Material bodyFallback = null;
		for ( int i = 0; i < cnt; i++ )
		{
			var orig = (activeGroupMats is not null && activeGroupMats[i] is not null) ? activeGroupMats[i] : mr.Materials.GetOriginal( i );
			var n = orig?.Name ?? "";
			if ( orig is not null
				&& !IsErrorMaterial( orig )
				&& orig.GetFeature( "F_TRANSLUCENT" ) == 0
				&& !n.Contains( "lense", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "linza", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "glass", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "arc9/rt", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "glock_attach", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "sticker_placeholder", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "jmod/ballistic_mask", StringComparison.OrdinalIgnoreCase )
				&& !n.Contains( "vest_jhee4", StringComparison.OrdinalIgnoreCase )
				&& !(isKnuckles && i == 0)
				&& !IsEmbeddedArmMaterial( n ) )
			{
				// Networked renderers only ever receive real mounted assets (never runtime CreateCopy)
				bodyFallback = (isWeapon && !isNet) ? GetCalibratedWeaponMaterial( orig ) : (!isNet ? ClampRunawayPhong( orig ) : orig);
				break;
			}
		}
		bool changed = false;
		for ( int i = 0; i < cnt; i++ )
		{
			// Preserve intentional valid overrides already applied (e.g. PiP RT scope, holo lens, FixErrMatSlot)
			var existingOv = mr.Materials.GetOverride( i );
			if ( existingOv is not null && !IsErrorMaterial( existingOv ) ) continue;

			var orig = (activeGroupMats is not null && activeGroupMats[i] is not null) ? activeGroupMats[i] : mr.Materials.GetOriginal( i );
			var n = orig?.Name ?? "";
			bool isErr = IsErrorMaterial( orig );

			// Suppress unused NMRIH $no_draw maglite cylinders (v_me_hatchet / v_me_pipe_lead checkerboards!), knuckles slot 0 blank,
			// embedded viewmodel arms, sticker placeholders, and scotchanim missing hands on local (!isNet) renderers.
			bool isNoDrawMaglite = n.Contains( "v_item_maglite", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "w_item_maglite", StringComparison.OrdinalIgnoreCase );
			if ( !isNet && (isNoDrawMaglite
				|| (isKnuckles && i == 0 && (isErr || n.Contains( "blank", StringComparison.OrdinalIgnoreCase )))
				|| (isWeapon && (IsEmbeddedArmMaterial( n )
					|| (isScotchAnim && i == 1 && isErr)
					|| n.Contains( "sticker_placeholder", StringComparison.OrdinalIgnoreCase )))) )
			{
				var invis = GetInvisibleMaterial();
				if ( invis is not null ) { mr.Materials.SetOverride( i, invis ); changed = true; }
			}
			// Authentic Lua weapon submaterials for broken-texture or all-error weapons
			else if ( isTranqM9 && isErr )
			{
				string targetVmt = i == 2
					? "mount://gmod/materials/models/weapons/arccw/ur_m1911/m45_glow.vmt.vmat"
					: "mount://gmod/materials/models/weapons/tfa_ins2/nova/weapon_m590a1_dm.vmt.vmat";
				var ov = TryResolveWeaponFallback( targetVmt, isWeapon, isNet ) ?? bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( (isGrapple || isShuriken) && isErr )
			{
				var ov = TryResolveWeaponFallback( "mount://gmod/materials/models/shiny.vmt.vmat", isWeapon: false, isNet )
					?? bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( (isBrowningHp && i == 1 && isErr) || (isAb10OrTec9 && i == 1) )
			{
				var ov = TryResolveWeaponFallback( "mount://gmod/materials/pwb/models/weapons/v_tmp/bullet.vmt.vmat", isWeapon: false, isNet )
					?? bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isP22 && (i == 0 || i == 1) )
			{
				string targetVmt = i == 0
					? "mount://gmod/materials/models/zcity/skins/walther_p22/classic/walther2.vmt.vmat"
					: "mount://gmod/materials/models/zcity/skins/walther_p22/classic/walther1.vmt.vmat";
				var ov = TryResolveWeaponFallback( targetVmt, isWeapon, isNet );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isPluviska && isErr )
			{
				var ov = TryResolveWeaponFallback( "mount://gmod/materials/phoenix_storms/gear.vmt.vmat", isWeapon: false, isNet )
					?? bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isCrowbar2 && isErr )
			{
				var ov = TryResolveWeaponFallback( "mount://gmod/materials/models/weapons/tfa_nmrih/me_crowbar/w_me_crowbar_d.vmt.vmat", isWeapon: false, isNet )
					?? bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( n.Contains( "glock_attach", StringComparison.OrdinalIgnoreCase ) || (isGlock && isErr) )
			{
				Material ov;
				if ( isNet )
				{
					ov = bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				}
				else
				{
					_glockBodyMat ??= ResolveMaterial( "mount://gmod/materials/models/weapons/arccw/ud_glock/glock.vmt.vmat" );
					ov = (_glockBodyMat is not null ? GetCalibratedWeaponMaterial( _glockBodyMat ) : null)
						?? bodyFallback
						?? Material.Load( "materials/dev/primary_black.vmat" );
				}
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			// Broken-VTF existing VMTs (ballistic_mask.vmt missing ballistic_mask_color.vtf; vest_jhee4.vmt missing tex_jack_cordura.vtf)
			// and all-error barney_helmet.mdl (authentic Lua sal/hanker.vmt)
			else if ( isBallisticMask && (isErr || n.Contains( "jmod/ballistic_mask", StringComparison.OrdinalIgnoreCase )) )
			{
				_ballisticMaskMat ??= ResolveMaterial( "mount://gmod/materials/griggs/models/ballistic_mask_grunt.vmt.vmat" )
					?? ResolveMaterial( "mount://gmod/materials/griggs/models/ballistic_mask_2011x.vmt.vmat" );
				var ov = (_ballisticMaskMat is not null ? GetClampedMaterial( _ballisticMaskMat, isNet ) : null)
					?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( n.Contains( "vest_jhee4", StringComparison.OrdinalIgnoreCase ) || (isKevlarVest && isErr) )
			{
				_kevlarVestMat ??= ResolveMaterial( "mount://gmod/materials/models/lightvest/accs_diff_000_b_uni.vmt.vmat" );
				var ov = (_kevlarVestMat is not null ? GetClampedMaterial( _kevlarVestMat, isNet ) : null)
					?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isBarneyHelmet && (isErr || n.Contains( "_fallback", StringComparison.OrdinalIgnoreCase )) )
			{
				_barneyHelmetMat ??= ResolveMaterial( "mount://gmod/materials/sal/hanker.vmt.vmat" );
				var ov = (_barneyHelmetMat is not null ? GetClampedMaterial( _barneyHelmetMat, isNet ) : null)
					?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isM98b && isErr )
			{
				var ov = isNet ? Material.Load( "materials/dev/primary_black.vmat" ) : GetScopeGlassMaterial();
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			// Optic glass error slots (optic14 slot 0 rtglass, optic9 slot 2 eft_sope_ta01_lens) -> clear glass instead of opaque metal bodyFallback!
			else if ( isErr && ((isElcan && i == 0) || (isAcog && i == 2) || (replaceLenses && (n.Contains( "lens", StringComparison.OrdinalIgnoreCase ) || n.Contains( "linza", StringComparison.OrdinalIgnoreCase ) || n.Contains( "glass", StringComparison.OrdinalIgnoreCase ) || n.Contains( "rtglass", StringComparison.OrdinalIgnoreCase )))) )
			{
				var ov = isNet ? Material.Load( "materials/dev/primary_black.vmat" ) : GetClearOpticGlassMaterial();
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isLizard && i == 2 && isErr )
			{
				var ov = Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( isErr )
			{
				var ov = bodyFallback ?? Material.Load( "materials/dev/primary_black.vmat" );
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( replaceLenses && (n.Contains( "_lense", StringComparison.OrdinalIgnoreCase ) || n.Contains( "/lense", StringComparison.OrdinalIgnoreCase ) || n.Contains( "linza", StringComparison.OrdinalIgnoreCase )) )
			{
				var ov = isNet ? Material.Load( "materials/dev/primary_black.vmat" ) : GetClearOpticGlassMaterial();
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			else if ( replaceLenses && n.Contains( "arc9/rt", StringComparison.OrdinalIgnoreCase ) )
			{
				var ov = isNet ? Material.Load( "materials/dev/primary_black.vmat" ) : GetScopeGlassMaterial();
				if ( ov is not null ) { mr.Materials.SetOverride( i, ov ); changed = true; }
			}
			// Clamp/calibrate local slots (including Skin > 0 active MaterialGroup materials via activeGroupMats without clobbering back to Skin 0!)
			else if ( !isNet && (!hasAltSkin || activeGroupMats is not null) && orig is not null )
			{
				var cal = isWeapon ? GetCalibratedWeaponMaterial( orig ) : ClampRunawayPhong( orig );
				if ( cal is not null && !ReferenceEquals( cal, orig ) )
				{
					mr.Materials.SetOverride( i, cal );
					changed = true;
				}
			}
		}
		if ( changed ) mr.Materials.Apply();
		// Only reset tint on local weapons (NEVER wipe colorable accessory tints like bandana/hood/christmas hat!)
		if ( isWeapon && !isNet ) mr.Tint = Color.White;
	}

	public static void ApplyWeaponVisuals( ModelRenderer mr, ZGModWeaponAsset asset, bool applyBodyGroups = true )
	{
		if ( !mr.IsValid() || mr.Model is null ) return;
		// Always wipe stale material overrides, skin group, bodygroups, and bone overrides when applying visuals
		// (prevents fallback-model or previous-weapon overrides from sticking after cold async Model.LoadAsync swaps!)
		mr.ClearMaterialOverrides();
		if ( mr is SkinnedModelRenderer smrClear && smrClear.SceneModel.IsValid() )
			smrClear.SceneModel.ClearBoneOverrides();
		if ( applyBodyGroups )
			ResetBodyGroups( mr );
		ApplySkin( mr, asset?.Skin ?? 0 );
		if ( asset is not null && applyBodyGroups && !string.IsNullOrEmpty( asset.BodyGroups ) )
			ApplyBodyGroups( mr, asset.BodyGroups );
		FixMissingMaterials( mr, false, isWeapon: true );
		if ( asset is not null )
		{
			bool isNet = IsNetworkedRenderer( mr );
			string mdlName = (mr.Model.Name ?? mr.Model.ResourcePath ?? "").Replace( '\\', '/' );

			// Calibrate Skin 1 Deagle (deagle_black) cleanly without clobbering back to Skin 0 chrome
			if ( !isNet && asset.Skin == 1 && mdlName.Contains( "c_ud_deagle", StringComparison.OrdinalIgnoreCase ) )
			{
				var deagleBlack = TryResolveWeaponFallback( "mount://gmod/materials/models/weapons/arccw/ur_deagle/deagle_black.vmt.vmat", isWeapon: true, isNet: false );
				if ( deagleBlack is not null )
				{
					bool skinChanged = false;
					for ( int i = 0; i < mr.Materials.Count; i++ )
					{
						var origName = mr.Materials.GetOriginal( i )?.Name ?? "";
						if ( origName.Contains( "deagle", StringComparison.OrdinalIgnoreCase ) || i == asset.FixErrMatSlot )
						{
							mr.Materials.SetOverride( i, deagleBlack );
							skinChanged = true;
						}
					}
					if ( skinChanged ) mr.Materials.Apply();
				}
			}

			// Authentic Type-59 grenade skin (weapon_hg_type59_tpik shares c_rgd5.mdl with weapon_hg_rgd_tpik; distinguish via asset.Model)
			if ( asset.Model?.Contains( "w_jj_fraggrenade", StringComparison.OrdinalIgnoreCase ) == true
				&& mdlName.Contains( "c_rgd5", StringComparison.OrdinalIgnoreCase ) )
			{
				var type59Mat = TryResolveWeaponFallback( "mount://gmod/materials/models/weapons/nam/type59.vmt.vmat", isWeapon: false, isNet );
				if ( type59Mat is not null && mr.Materials.Count > 0 )
				{
					mr.Materials.SetOverride( 0, type59Mat );
					mr.Materials.Apply();
				}
			}

			if ( asset.FixErrMatSlot >= 0 && asset.FixErrMatSlot < mr.Materials.Count )
			{
				Material ov = null;
				if ( !isNet && asset.Model?.Contains( "c_ud_deagle", StringComparison.OrdinalIgnoreCase ) == true )
					ov = ResolveMaterial( "mount://gmod/materials/models/weapons/arccw/ur_deagle/deagle_black.vmt.vmat" );
				ov ??= isNet ? Material.Load( "materials/dev/primary_black.vmat" ) : GetScopeGlassMaterial();
				if ( ov is not null )
				{
					if ( !isNet ) ov = GetCalibratedWeaponMaterial( ov );
					mr.Materials.SetOverride( asset.FixErrMatSlot, ov );
					mr.Materials.Apply();
				}
			}
			if ( !string.IsNullOrEmpty( asset.HideBone ) && mr is SkinnedModelRenderer smr )
				HideBoneTree( smr, asset.HideBone );
			if ( !Application.IsDedicatedServer )
			{
				if ( !string.IsNullOrEmpty( asset.FireSound ) ) PreloadSound( asset.FireSound );
				if ( !string.IsNullOrEmpty( asset.SuppressedSound ) ) PreloadSound( asset.SuppressedSound );
			}
		}
	}

	public static void HideBoneTree( SkinnedModelRenderer smr, string boneName )
	{
		if ( !smr.IsValid() || smr.Model is null || !smr.SceneModel.IsValid() || string.IsNullOrEmpty( boneName ) ) return;
		var root = smr.Model.Bones?.GetBone( boneName );
		if ( root is null ) return;
		var hidden = new Transform( Vector3.Zero, Rotation.Identity, 0.0001f );
		void Rec( BoneCollection.Bone b )
		{
			if ( b.Index >= 0 )
				smr.SceneModel.SetBoneOverride( b.Index, in hidden );
			if ( b.Children is null ) return;
			foreach ( var ch in b.Children ) Rec( ch );
		}
		Rec( root );
	}

	public static string GetShellModelForAmmo( string ammoType )
	{
		if ( string.IsNullOrEmpty( ammoType ) ) return ZGModAssets.Shell9mm;
		var s = ammoType.ToLowerInvariant();
		if ( s.Contains( "12/" ) || s.Contains( "20/" ) || s.Contains( "23x" ) || s.Contains( "gauge" ) ) return ZGModAssets.Shell12ga;
		if ( s.Contains( "5.45" ) ) return ZGModAssets.Shell545;
		if ( s.Contains( "5.56" ) || s.Contains( "223" ) ) return ZGModAssets.Shell556;
		if ( s.Contains( "7.62x39" ) || s.Contains( "366" ) ) return ZGModAssets.Shell762x39;
		if ( s.Contains( "7.62x51" ) || s.Contains( "7.62x54" ) || s.Contains( "308" ) || s.Contains( "7.92" ) || s.Contains( "338" ) ) return ZGModAssets.Shell762x51;
		if ( s.Contains( "45" ) || s.Contains( "357" ) || s.Contains( "44" ) ) return ZGModAssets.Shell45;
		if ( s.Contains( "50" ) || s.Contains( "14.5" ) ) return ZGModAssets.Shell50;
		return ZGModAssets.Shell9mm;
	}

	private static readonly Dictionary<Model, BBox> TightBoundsCache = new();
	private static int _tightBoundsGen;
	private const int ExpectedTightBoundsGen = 1;

	/// <summary>
	/// Computes tight vertex-based AABB (ignoring invisible A-pose ValveBiped skeleton bones).
	/// Cached per Model so GetVertices() is only invoked once.
	/// </summary>
	public static BBox GetTightVertexBounds( Model m )
	{
		if ( m is null ) return default;
		if ( _tightBoundsGen != ExpectedTightBoundsGen ) { TightBoundsCache.Clear(); _tightBoundsGen = ExpectedTightBoundsGen; }
		if ( TightBoundsCache.TryGetValue( m, out var cached ) ) return cached;
		try
		{
			var verts = m.GetVertices();
			if ( verts is not null && verts.Length > 0 )
			{
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				for ( int i = 0; i < verts.Length; i++ )
				{
					var p = verts[i].Position;
					min = Vector3.Min( min, p );
					max = Vector3.Max( max, p );
				}
				var box = new BBox( min, max );
				TightBoundsCache[m] = box;
				return box;
			}
		}
		catch { }
		var fb = m.Bounds;
		TightBoundsCache[m] = fb;
		return fb;
	}

	private static List<string> _cachedMaps;
	public static IReadOnlyList<string> GetMountedMaps()
	{
		EnsureIndexed();
		if ( IsPackBundled && !_externalMountsLoaded )
		{
			// Kick off lazy external mount discovery for GMod .bsp maps without blocking UI/boot
			_ = EnsureExternalMountsForMapsAsync();
			return Array.Empty<string>();
		}
		if ( _cachedMaps is not null && _cachedMaps.Count > 0 ) return _cachedMaps;
		var list = new List<string>();
		foreach ( var p in KnownPaths )
		{
			if ( p.StartsWith( "mount://gmod/maps/", StringComparison.OrdinalIgnoreCase ) && p.EndsWith( ".bsp.scene", StringComparison.OrdinalIgnoreCase ) )
			{
				var name = p.Substring( "mount://gmod/maps/".Length );
				name = name.Substring( 0, name.Length - ".bsp.scene".Length );
				if ( !name.Contains( '/' ) && !string.IsNullOrWhiteSpace( name ) )
					list.Add( name );
			}
		}
		list.Sort( StringComparer.OrdinalIgnoreCase );
		if ( IsInitialized ) _cachedMaps = list;
		return list;
	}

	public static string ResolveWeaponIcon( string weaponId )
	{
		if ( string.IsNullOrEmpty( weaponId ) || !ZGModAssets.Weapons.TryGetValue( weaponId, out var a ) ) return null;
		return ResolvePath( a.Icon );
	}

	public static string ResolveArmorDropModelPath( string armorId )
	{
		if ( string.IsNullOrEmpty( armorId ) || !ZGModAssets.Armor.TryGetValue( armorId, out var a ) ) return null;
		return ResolvePath( a.DropModel );
	}

	public static string ResolveArmorWearModelPath( string armorId )
	{
		if ( string.IsNullOrEmpty( armorId ) || !ZGModAssets.Armor.TryGetValue( armorId, out var a ) ) return null;
		return ResolvePath( a.WearModel );
	}

	public static string ResolveArmorIcon( string armorId )
	{
		if ( string.IsNullOrEmpty( armorId ) || !ZGModAssets.Armor.TryGetValue( armorId, out var a ) ) return null;
		return ResolvePath( a.Icon );
	}

	public static string ResolveAwardIcon( string key )
	{
		if ( string.IsNullOrEmpty( key ) ) return null;
		return ResolvePath( $"mount://gmod/materials/vgui/mats_jack_awards/{key}.vtf.vtex" )
			?? ResolvePath( $"mount://gmod/materials/vgui/mats_jack_awards/{key}.png.vtex" );
	}

	public static string ResolveMapThumb( string mapName )
	{
		if ( string.IsNullOrEmpty( mapName ) || mapName == "zcity_block" || mapName == "random" ) return null;
		return ResolvePath( $"mount://gmod/maps/thumb/{mapName}.png.vtex" )
			?? ResolvePath( $"mount://gmod/materials/maps/thumb/{mapName}.png.vtex" )
			?? ResolvePath( $"mount://gmod/maps/thumb/{mapName}.vtf.vtex" );
	}

	/// <summary>
	/// Returns a cached mounted Model immediately if ready (including when s&box's engine already has the model loaded
	/// synchronously, setting isMounted = true without invoking onLoaded); otherwise returns fallback and kicks off
	/// async load, guaranteed to invoke onLoaded(model) strictly on a subsequent main-thread frame.
	/// </summary>
	public static Model GetModelOrFallback( string mountPath, string fallbackPath, Action<Model> onLoaded, out bool isMounted )
	{
		isMounted = false;
		if ( !string.IsNullOrEmpty( mountPath ) && !ModelFailed.Contains( mountPath ) )
		{
			if ( ModelCache.TryGetValue( mountPath, out var cached ) && cached is not null )
			{
				isMounted = true;
				return cached;
			}
			if ( TryStartOrJoinModelLoad( mountPath, onLoaded, out var syncLoaded ) )
			{
				isMounted = true;
				return syncLoaded;
			}
		}
		return string.IsNullOrEmpty( fallbackPath ) ? null : Model.Load( fallbackPath );
	}

	private static bool TryStartOrJoinModelLoad( string mountPath, Action<Model> onLoaded, out Model syncLoaded )
	{
		syncLoaded = null;
		if ( ModelFailed.Contains( mountPath ) ) return false;

		// Local bundled Workshop models (zcity_pack/...) can load synchronously right away with zero 1-frame fallback pop
		if ( !mountPath.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
		{
			try
			{
				var localMdl = Model.Load( mountPath );
				if ( localMdl is not null && !localMdl.IsError && localMdl.MeshCount > 0
					&& !(localMdl.Name?.Contains( "error", StringComparison.OrdinalIgnoreCase ) ?? false) )
				{
					ModelCache[mountPath] = localMdl;
					syncLoaded = localMdl;
					return true;
				}
			}
			catch { }
		}

		lock ( ModelWaiters )
		{
			if ( ModelWaiters.TryGetValue( mountPath, out var existingWaiters ) )
			{
				if ( onLoaded is not null ) existingWaiters.Add( onLoaded );
				return false;
			}
		}

		Task<Model> loadTask;
		try
		{
			loadTask = Model.LoadAsync( mountPath );
		}
		catch
		{
			ModelFailed.Add( mountPath );
			return false;
		}

		if ( loadTask is null )
		{
			ModelFailed.Add( mountPath );
			return false;
		}

		if ( loadTask.IsCompleted )
		{
			var m = loadTask.IsCompletedSuccessfully ? loadTask.Result : null;
			if ( m is not null && !m.IsError && m.MeshCount > 0 && !(m.Name?.Contains( "error", StringComparison.OrdinalIgnoreCase ) ?? false) )
			{
				ModelCache[mountPath] = m;
				syncLoaded = m;
				return true;
			}
			ModelFailed.Add( mountPath );
			return false;
		}

		lock ( ModelWaiters )
		{
			if ( ModelWaiters.TryGetValue( mountPath, out var existingWaiters ) )
			{
				if ( onLoaded is not null ) existingWaiters.Add( onLoaded );
				return false;
			}
			var waiters = new List<Action<Model>>( 2 );
			if ( onLoaded is not null ) waiters.Add( onLoaded );
			ModelWaiters[mountPath] = waiters;
		}

		_ = AwaitModelLoadAsync( mountPath, loadTask );
		return false;
	}

	private static async Task AwaitModelLoadAsync( string mountPath, Task<Model> loadTask )
	{
		try
		{
			// Guarantee onLoaded never fires synchronously before GetModelOrFallback returns even if loadTask finished on another thread right now
			bool finishedBeforeAwait = loadTask.IsCompleted;
			var m = await loadTask;
			if ( finishedBeforeAwait )
				await GameTask.Delay( 1 );
			await GameTask.MainThread();

			List<Action<Model>> toNotify = null;
			lock ( ModelWaiters )
			{
				if ( ModelWaiters.Remove( mountPath, out var list ) )
					toNotify = list;
			}

			if ( m is not null && !m.IsError && m.MeshCount > 0 && !(m.Name?.Contains( "error", StringComparison.OrdinalIgnoreCase ) ?? false) )
			{
				ModelCache[mountPath] = m;
				if ( toNotify is not null )
				{
					foreach ( var cb in toNotify )
					{
						try { cb?.Invoke( m ); } catch { }
					}
				}
			}
			else
			{
				ModelFailed.Add( mountPath );
			}
		}
		catch
		{
			ModelFailed.Add( mountPath );
		}
		finally
		{
			lock ( ModelWaiters ) ModelWaiters.Remove( mountPath );
		}
	}

	/// <summary>
	/// Canonicalizes a resolved mount:// sound path to its relative path after "/sound/" so stock HL2/CS:S/GMod
	/// sounds preloaded under one mount prefix (e.g. mount://gmod/sound/ambient/alarms/klaxon1.wav.vsnd) immediately
	/// satisfy lookups from another mount prefix (e.g. mount://hl2/sound/ambient/alarms/klaxon1.wav.vsnd).
	/// </summary>
	private static string SoundCacheKey( string resolved )
	{
		if ( string.IsNullOrEmpty( resolved ) ) return resolved;
		int idx = resolved.IndexOf( "/sound/", StringComparison.OrdinalIgnoreCase );
		return idx >= 0 ? resolved.Substring( idx + "/sound/".Length ) : resolved;
	}

	public static void PreloadSound( string canonical )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return;
		var resolved = ResolvePath( canonical );
		if ( string.IsNullOrEmpty( resolved ) ) return;
		var key = SoundCacheKey( resolved );
		if ( SoundCache.ContainsKey( key ) || SoundFailed.Contains( key ) || !SoundLoading.Add( key ) ) return;
		_ = LoadSoundAsync( resolved, key );
	}

	public static SoundFile TryGetSoundFile( string canonical )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return null;
		var resolved = ResolvePath( canonical );
		if ( string.IsNullOrEmpty( resolved ) ) return null;
		var key = SoundCacheKey( resolved );
		if ( SoundFailed.Contains( key ) ) return null;
		if ( SoundCache.TryGetValue( key, out var sf ) && sf is not null && sf.IsValid )
			return sf;
		PreloadSound( canonical );
		return null;
	}

	private static async Task LoadSoundAsync( string resolved, string key )
	{
		try
		{
			var sf = SoundFile.Load( resolved );
			if ( sf is not null )
			{
				await sf.LoadAsync();
				if ( sf.IsValid ) { SoundCache[key] = sf; return; }
			}
			SoundFailed.Add( key );
		}
		catch
		{
			SoundFailed.Add( key );
		}
		finally
		{
			SoundLoading.Remove( key );
		}
	}

	private static readonly string[] MosinShootSounds =
	[
		"mount://gmod/sound/weapons/easternfront/mosin/m44_fp - copy (2).wav.vsnd",
		"mount://gmod/sound/weapons/easternfront/mosin/mn91_30_fp - copy (3).wav.vsnd",
		"mount://gmod/sound/weapons/easternfront/mosin/mn91_30_fp - copy.wav.vsnd",
		"mount://gmod/sound/weapons/easternfront/mosin/mn91_30_fp.wav.vsnd"
	];

	private static readonly string[] VocalFemalePains = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/female/pain_", ".mp3.vsnd", 1, 8 );
	private static readonly string[] VocalFemaleCoughs = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/female/cough_", ".mp3.vsnd", 1, 6 );
	private static readonly string[] VocalMaleBloodCoughs = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/real_sonar/male_cough", ".mp3.vsnd", 1, 4 );
	private static readonly string[] VocalFemaleBloodCoughs = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/real_sonar/female_cough", ".mp3.vsnd", 1, 4 );
	private static readonly string[] VocalMaleSneezes = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/male/sneez_", ".mp3.vsnd", 1, 4 );
	private static readonly string[] VocalFemaleSneezes = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/female/sneez_", ".mp3.vsnd", 1, 4 );
	private static readonly string[] VocalMaleWheezes = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/real_sonar/male_wheeze", ".mp3.vsnd", 1, 5 );
	private static readonly string[] VocalFemaleWheezes = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/real_sonar/female_wheeze", ".mp3.vsnd", 1, 5 );
	private static readonly string[] VocalHl2Drowns = BuildNumberedPaths( "mount://gmod/sound/player/pl_drown", ".wav.vsnd", 1, 3 );
	private static readonly string[] VocalMaleFreezing = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/male/freezing_", ".mp3.vsnd", 1, 8 );
	private static readonly string[] VocalFemaleFreezing = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/female/freezing_", ".mp3.vsnd", 1, 8 );
	private static readonly string[] VocalMaleBurns = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/male/burn/death_burn", ".mp3.vsnd", 1, 14 );
	private static readonly string[] VocalFemaleBurns = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/female/burn/death_burn", ".mp3.vsnd", 1, 10 );
	private static readonly string[] VocalMaleLaughs = BuildNumberedPaths( "mount://gmod/sound/zbattle/laugh/laugh", ".ogg.vsnd", 1, 7 );
	private static readonly string[] VocalFemaleLaughs = BuildNumberedPaths( "mount://gmod/sound/zbattle/laugh/f_laugh", ".ogg.vsnd", 1, 6 );
	private static readonly string[] VocalHungry = BuildNumberedPaths( "mount://gmod/sound/zcitysnd/uni/hungry_", ".mp3.vsnd", 1, 6 );
	private static readonly string[] VocalAgonal = BuildNumberedPaths( "mount://gmod/sound/breathing/agonalbreathing_", ".wav.vsnd", 1, 13 );
	private static readonly string[] VocalInhaleMale = BuildNumberedPaths( "mount://gmod/sound/breathing/inhale/male/inhale_0", ".wav.vsnd", 1, 4 );
	private static readonly string[] VocalInhaleFemale = BuildNumberedPaths( "mount://gmod/sound/breathing/inhale/female/inhale_0", ".wav.vsnd", 1, 5 );
	private static readonly string[] VocalExhaleMale = BuildNumberedPaths( "mount://gmod/sound/breathing/exhale/male/exhale_0", ".wav.vsnd", 1, 5 );
	private static readonly string[] VocalExhaleFemale = BuildNumberedPaths( "mount://gmod/sound/breathing/exhale/female/exhale_0", ".wav.vsnd", 1, 5 );

	private static readonly Dictionary<string, string[]> SoundScriptTable = new( StringComparer.OrdinalIgnoreCase )
	{
		["Flesh.ImpactHard"] = BuildNumberedPaths( "mount://gmod/sound/physics/flesh/flesh_impact_hard", ".wav.vsnd", 1, 6 ),
		["Flesh.ImpactSoft"] = BuildNumberedPaths( "mount://gmod/sound/physics/body/body_medium_impact_soft", ".wav.vsnd", 1, 7 ),
		["Concrete.ImpactHard"] = BuildNumberedPaths( "mount://gmod/sound/physics/concrete/concrete_impact_hard", ".wav.vsnd", 1, 3 ),
		["Concrete.ImpactSoft"] = BuildNumberedPaths( "mount://gmod/sound/physics/concrete/concrete_impact_soft", ".wav.vsnd", 1, 3 ),
		["SolidMetal.ImpactHard"] =
		[
			"mount://gmod/sound/physics/metal/metal_solid_impact_hard1.wav.vsnd",
			"mount://gmod/sound/physics/metal/metal_solid_impact_hard4.wav.vsnd",
			"mount://gmod/sound/physics/metal/metal_solid_impact_hard5.wav.vsnd"
		],
		["SolidMetal.ImpactSoft"] = BuildNumberedPaths( "mount://gmod/sound/physics/metal/metal_solid_impact_soft", ".wav.vsnd", 1, 3 ),
		["Canister.ImpactHard"] = BuildNumberedPaths( "mount://gmod/sound/physics/metal/metal_canister_impact_hard", ".wav.vsnd", 1, 3 ),
		["Canister.ImpactSoft"] = BuildNumberedPaths( "mount://gmod/sound/physics/metal/metal_canister_impact_soft", ".wav.vsnd", 1, 3 ),
		["GlassBottle.ImpactHard"] = BuildNumberedPaths( "mount://gmod/sound/physics/glass/glass_bottle_impact_hard", ".wav.vsnd", 1, 3 ),
		["GlassBottle.ImpactSoft"] =
		[
			"mount://gmod/sound/physics/glass/glass_impact_soft1.wav.vsnd",
			"mount://gmod/sound/physics/glass/glass_impact_soft2.wav.vsnd",
			"mount://gmod/sound/physics/glass/glass_impact_soft3.wav.vsnd",
			"mount://gmod/sound/physics/glass/glass_bottle_impact_hard1.wav.vsnd"
		],
		["Plastic_Box.ImpactHard"] = BuildNumberedPaths( "mount://gmod/sound/physics/plastic/plastic_box_impact_hard", ".wav.vsnd", 1, 4 ),
		["Plastic_Box.ImpactSoft"] = BuildNumberedPaths( "mount://gmod/sound/physics/plastic/plastic_box_impact_soft", ".wav.vsnd", 1, 4 ),
		["Wood.ImpactHard"] = BuildNumberedPaths( "mount://gmod/sound/physics/wood/wood_box_impact_hard", ".wav.vsnd", 1, 6 ),
		["Wood.ImpactSoft"] = BuildNumberedPaths( "mount://gmod/sound/physics/wood/wood_box_impact_soft", ".wav.vsnd", 1, 3 ),
		["Mosin-Nagant_Shoot"] = MosinShootSounds,
		["Weapon_FlareGun.Burn"] = [ "mount://gmod/sound/snds_jack_gmod/flareburn.wav.vsnd" ]
	};

	private static string[] BuildNumberedPaths( string prefix, string suffix, int from, int to )
	{
		var arr = new string[to - from + 1];
		for ( int i = from; i <= to; i++ )
			arr[i - from] = $"{prefix}{i}{suffix}";
		return arr;
	}

	private static string NormalizeSoundCanonical( string p )
	{
		if ( string.IsNullOrWhiteSpace( p ) ) return null;
		var c = p.Trim().Replace( '\\', '/' ).TrimStart( '/', ')', '^', '*', '#', '@', '<', '>', '!' );
		if ( string.IsNullOrEmpty( c ) ) return null;
		if ( string.Equals( c, "Mosin-Nagant_Shoot", StringComparison.OrdinalIgnoreCase ) )
			return Game.Random.FromArray( MosinShootSounds );
		if ( !c.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( !c.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) ) c = "sound/" + c;
			c = "mount://gmod/" + c;
		}
		if ( c.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase )
			|| c.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase )
			|| c.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase ) )
			c += ".vsnd";
		return c;
	}

	private static async Task PreloadSecondaryAudioAsync( int gen )
	{
		if ( Application.IsDedicatedServer ) return;
		try
		{
			var queue = new List<string>( 640 );
			void AddAll( IEnumerable<string> items ) { foreach ( var s in items ) queue.Add( s ); }

			// SoundScript impact wavs
			foreach ( var kv in SoundScriptTable ) AddAll( kv.Value );

			// Organism vocals, breathing, medical, gore, melee & shield impacts
			AddAll( VocalFemalePains ); AddAll( VocalFemaleCoughs );
			AddAll( VocalMaleBloodCoughs ); AddAll( VocalFemaleBloodCoughs );
			AddAll( VocalMaleSneezes ); AddAll( VocalFemaleSneezes );
			AddAll( VocalMaleWheezes ); AddAll( VocalFemaleWheezes );
			AddAll( VocalHl2Drowns );
			AddAll( VocalMaleFreezing ); AddAll( VocalFemaleFreezing );
			AddAll( VocalMaleBurns ); AddAll( VocalFemaleBurns );
			AddAll( VocalMaleLaughs ); AddAll( VocalFemaleLaughs );
			AddAll( VocalHungry ); AddAll( VocalAgonal );
			AddAll( VocalInhaleMale ); AddAll( VocalInhaleFemale );
			AddAll( VocalExhaleMale ); AddAll( VocalExhaleFemale );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_burp.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_fart.wav.vsnd" );
			for ( int i = 1; i <= 6; i++ )
			{
				queue.Add( $"mount://gmod/sound/snds_jack_hmcd_breathing/m{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/snds_jack_hmcd_breathing/f{i}.wav.vsnd" );
			}
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/physics/flesh/flesh_squishy_impact_hard{i}.wav.vsnd" );
			for ( int i = 1; i <= 6; i++ ) queue.Add( $"mount://gmod/sound/physics/body/body_medium_impact_hard{i}.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/physics/concrete/boulder_impact_hard{i}.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/physics/glass/glass_pottery_break{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/zcity/healing/bloodbag_spear_0.wav.vsnd" );
			for ( int i = 1; i <= 8; i++ ) queue.Add( $"mount://gmod/sound/zcity/healing/bloodbag_loop_{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_sss.wav.vsnd" );
			for ( int i = 15; i <= 18; i++ ) queue.Add( $"mount://gmod/sound/snds_jack_gmod/ez_medical/{i}.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/snd_jack_hmcd_eat{i}.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ ) queue.Add( $"mount://gmod/sound/snd_jack_hmcd_drink{i}.wav.vsnd" );
			for ( int i = 1; i <= 5; i++ ) queue.Add( $"mount://gmod/sound/snds_jack_gmod/equip{i}.wav.vsnd" );
			for ( int i = 1; i <= 7; i++ ) queue.Add( $"mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_0{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/slam/throw.wav.vsnd" );
			for ( int i = 1; i <= 5; i++ ) queue.Add( $"mount://gmod/sound/player/shove_0{i}.wav.vsnd" );
			// Skip weapons/melee/blunt_light1..8.wav (corrupted trailing RIFF chunks fail s&box WAV parser; redirected to blunt_heavy1..6)
			for ( int i = 1; i <= 6; i++ ) queue.Add( $"mount://gmod/sound/weapons/melee/blunt_heavy{i}.wav.vsnd" );
			for ( int i = 1; i <= 6; i++ ) queue.Add( $"mount://gmod/sound/weapons/tfa/melee{i}.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ ) queue.Add( $"mount://gmod/sound/weapons/tfa/melee_hit_world{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/pwb2/weapons/mac11/draw.wav.vsnd" );
			queue.Add( "mount://gmod/sound/tapetear.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/tasty/empty.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_axehit.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_knifehit.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_knifestab.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_slash.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_knifedraw.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_hammerhit.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_ducttape.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_pillsbounce.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_foodbounce.wav.vsnd" );

			// UI, pickups, doors, EFT attachment foley, explosives, world & mode stingers
			queue.Add( "mount://gmod/sound/glide/headlights_on.wav.vsnd" );
			queue.Add( "mount://gmod/sound/buttons/button10.wav.vsnd" );
			queue.Add( "mount://gmod/sound/buttons/button14.wav.vsnd" );
			queue.Add( "mount://gmod/sound/buttons/button15.wav.vsnd" );
			queue.Add( "mount://gmod/sound/buttons/button16.wav.vsnd" );
			queue.Add( "mount://gmod/sound/buttons/button24.wav.vsnd" );
			queue.Add( "mount://gmod/sound/buttons/blip1.wav.vsnd" );
			for ( int i = 1; i <= 7; i++ )
			{
				queue.Add( $"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in{i}.ogg.vsnd" );
				queue.Add( $"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_out{i}.ogg.vsnd" );
			}
			foreach ( var fn in new[] { "weap_ar_pickup", "weap_bolt_catch", "weap_bolt_out", "weap_dmr_pickup", "weap_dmr_use", "weap_pump_drop", "weap_rifle_drop", "weap_rifle_pickup", "weap_rifle_use" } )
				queue.Add( $"mount://gmod/sound/arc9_eft_shared/{fn}.ogg.vsnd" );
			for ( int i = 1; i <= 5; i++ ) queue.Add( $"mount://gmod/sound/player/weapon_draw_0{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/p99/fireselect.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/p99/slideback.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/ins2/p80/m9_empty.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/tfa_ins2_sr25_eft/m14_empty.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_ammobox.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/latchlocked2.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/latchunlocked1.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ ) queue.Add( $"mount://gmod/sound/doors/vent_open{i}.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/physics/wood/wood_crate_impact_hard{i}.wav.vsnd" );
			for ( int i = 1; i <= 5; i++ ) queue.Add( $"mount://gmod/sound/physics/wood/wood_crate_break{i}.wav.vsnd" );
			for ( int i = 1; i <= 2; i++ ) queue.Add( $"mount://gmod/sound/physics/wood/wood_furniture_break{i}.wav.vsnd" );
			for ( int i = 1; i <= 5; i++ ) queue.Add( $"mount://gmod/sound/physics/wood/wood_plank_impact_hard{i}.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ )
			{
				queue.Add( $"mount://gmod/sound/m67/m67_detonate_0{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/m67/m67_detonate_far_dist_0{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/ied/ied_detonate_0{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/ied/ied_detonate_dist_0{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/metal/metal_grenade_impact_hard{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/metal/weapon_impact_hard{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/metal/weapon_impact_soft{i}.wav.vsnd" );
			}
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/physics/metal/metal_solid_impact_bullet{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_bigsplodeclose.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_fragsplodeclose.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/m67/handling/m67_pinpull.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/m67/m67_spooneject.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/m67/m67_throw_01.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/flashbang/flashbang_explode1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/flashbang/flashbang_explode2.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/smokegrenade/sg_explode.wav.vsnd" );
			queue.Add( "mount://gmod/sound/garrysmod/ui_hover.wav.vsnd" );
			queue.Add( "mount://gmod/sound/garrysmod/ui_click.wav.vsnd" );
			queue.Add( "mount://gmod/sound/common/wpn_moveselect.wav.vsnd" );
			queue.Add( "mount://gmod/sound/common/wpn_select.wav.vsnd" );
			queue.Add( "mount://gmod/sound/common/wpn_denyselect.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/default_locked.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/wood_move1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/door_wood_close1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/m4a1/m4a1_magout.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/m4a1/m4a1_magain.wav.vsnd" );
			queue.Add( "mount://gmod/sound/pwb/weapons/fnp45/clipout.wav.vsnd" );
			queue.Add( "mount://gmod/sound/pwb/weapons/fnp45/clipin.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ )
			{
				queue.Add( $"mount://gmod/sound/physics/concrete/concrete_impact_bullet{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/wood/wood_solid_impact_bullet{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/glass/glass_impact_bullet{i}.wav.vsnd" );
			}
			for ( int i = 1; i <= 5; i++ ) queue.Add( $"mount://gmod/sound/zbattle/footstep/hardbarefoot{i}.ogg.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_spoonfling.ogg.vsnd" );
			queue.Add( "mount://gmod/sound/m9/m9_fp.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/grenade/tick1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/npc/turret_floor/ping.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_fireworkpop5.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/molotov/molotov_detonate.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_firebomb.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snds_jack_gmod/flareburn.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_chargecapacitor.wav.vsnd" );
			queue.Add( "mount://gmod/sound/nokia.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_bombrig.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/water/leak_1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/fire/fire_small_loop1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/fire/fire_small_loop2.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/fire/fire_med_loop1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/fire/fire_big_loop1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/fire/firebig.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/fire/mtov_flame2.wav.vsnd" );
			queue.Add( "mount://gmod/sound/f_firematch_strike.wav.vsnd" );
			// Additional explosives, loops, weapons, tools, doors, UI & NPC cues (fixes cold-cache first-play misses)
			queue.Add( "mount://gmod/sound/weapons/ins2rpg7/rpg_rocket_loop.wav.vsnd" );
			for ( int i = 1; i <= 7; i++ ) queue.Add( $"mount://gmod/sound/snds_jack_gmod/toolbox{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/snowball/snowball_impact01.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/snowball/snowball_impact02.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/bugbait/bugbait_impact1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/bugbait/bugbait_impact3.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/bugbait/bugbait_squeeze1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/pistol/pistol_empty.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snds_jack_gmod/wtfboom.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/tfa_ins2/mp5a4/mp5k_boltback.wav.vsnd" );
			queue.Add( "mount://gmod/sound/physics/metal/soda_can_impact_hard2.wav.vsnd" );
			queue.Add( "mount://gmod/sound/nail_pull.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/molotov/handling/molotov_lighter_open.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/molotov/handling/molotov_lighter_strike.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/molotov/handling/molotov_throw_burning.wav.vsnd" );
			queue.Add( "mount://gmod/sound/fire_extinguisher/fire_extinguisger_startloop.wav.vsnd" );
			queue.Add( "mount://gmod/sound/keypad3.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/tazer.wav.vsnd" );
			queue.Add( "mount://gmod/sound/pwb/weapons/knife/hitwall.wav.vsnd" );
			queue.Add( "mount://gmod/sound/weapons/mmod/stunstick/stunstick_swing1.wav.vsnd" );
			for ( int i = 1; i <= 9; i++ ) queue.Add( $"mount://gmod/sound/zbattle/berserk/unarmed{i}.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ ) queue.Add( $"mount://gmod/sound/zbattle/furry/lick{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/door1_move.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/door_metal_medium_open1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/door_metal_medium_close1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/doors/wood_stop1.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ )
			{
				queue.Add( $"mount://gmod/sound/physics/wood/wood_plank_impact_soft{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/metal/metal_box_impact_hard{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/physics/metal/metal_box_impact_soft{i}.wav.vsnd" );
			}
			queue.Add( "mount://gmod/sound/physics/metal/metal_box_break1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/physics/metal/metal_box_break2.wav.vsnd" );
			queue.Add( "mount://gmod/sound/physics/glass/glass_sheet_break1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/items/ammo_pickup.wav.vsnd" );
			queue.Add( "mount://gmod/sound/items/ammocrate_open.wav.vsnd" );
			for ( int i = 1; i <= 3; i++ ) queue.Add( $"mount://gmod/sound/npc/combine_soldier/pain{i}.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/npc/metropolice/pain{i}.wav.vsnd" );
			queue.Add( "mount://gmod/sound/npc/metropolice/vo/on1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/npc/zombie/zombie_alert1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/alarms/klaxon1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/ambient/alarms/razortrain_horn1.wav.vsnd" );
			queue.Add( "mount://gmod/sound/snd_jack_hmcd_heli2.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/csgo_round.wav.vsnd" );
			queue.Add( "mount://gmod/sound/zbattle/riot.wav.vsnd" );
			queue.Add( "mount://gmod/sound/music_themes/ghetto_start.wav.vsnd" );
			queue.Add( "mount://gmod/sound/zbattle/hellyeah.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/zbattle/criresp/failedSWAT.mp3.vsnd" );
			queue.Add( "mount://gmod/sound/zbattle/criresp/barricadedsuspectstart.mp3.vsnd" );

			// All 10 shell bounce surfaces (outdoor + indoor) & 50cal links
			string[] shellSurfaces = [ "default", "metal", "wood", "grass", "carpet", "sand", "water", "dirt", "gravel", "leaves" ];
			foreach ( var surf in shellSurfaces )
			{
				for ( int i = 1; i <= 5; i++ )
				{
					queue.Add( $"mount://gmod/sound/zcity/shells/shell_39mm_{surf}_{i}.mp3.vsnd" );
					queue.Add( $"mount://gmod/sound/zcity/shells/shell_39mm_{surf}_int_{i}.mp3.vsnd" );
					queue.Add( $"mount://gmod/sound/zcity/shells/shell_12ga_{surf}_{i}.mp3.vsnd" );
					queue.Add( $"mount://gmod/sound/zcity/shells/shell_12ga_{surf}_int_{i}.mp3.vsnd" );
				}
			}
			for ( int i = 1; i <= 8; i++ ) queue.Add( $"mount://gmod/sound/weapons/shells/m249_link_concrete_0{i}.wav.vsnd" );

			// Footsteps (civilian, military, Combine, Metrocop, Zombie, ladder)
			for ( int i = 1; i <= 6; i++ )
			{
				queue.Add( $"mount://gmod/sound/npc/combine_soldier/gear{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/npc/metropolice/gear{i}.wav.vsnd" );
			}
			for ( int i = 1; i <= 3; i++ )
			{
				queue.Add( $"mount://gmod/sound/npc/zombie/foot{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/npc/zombie/foot_slide{i}.wav.vsnd" );
				queue.Add( $"mount://gmod/sound/npc/zombie/claw_strike{i}.wav.vsnd" );
			}
			for ( int i = 1; i <= 2; i++ ) queue.Add( $"mount://gmod/sound/npc/zombie/claw_miss{i}.wav.vsnd" );
			for ( int i = 1; i <= 4; i++ ) queue.Add( $"mount://gmod/sound/player/footsteps/ladder{i}.wav.vsnd" );
			string[] stepSurfs = [ "concrete", "dirt", "grass", "gravel", "metal", "metalgrate", "mud", "sand", "tile", "wood", "woodpanel", "chainlink", "duct", "glass", "slosh", "wade", "ladder" ];
			foreach ( var surf in stepSurfs )
			{
				int milMax = surf == "wade" ? 4 : (surf == "chainlink" ? 8 : 11);
				for ( int i = 1; i <= 11; i++ )
				{
					queue.Add( $"mount://gmod/sound/zcitysnd/player/footsteps/{surf}{i}.wav.vsnd" );
					if ( i <= milMax )
						queue.Add( $"mount://gmod/sound/zcitysnd/player/footsteps_military/{surf}{i}.wav.vsnd" );
				}
			}
			// Stock HL2 fallback footsteps (used by snow since zcitysnd has 0 snow steps, Gordon class, and fallback surfaces)
			string[] hl2StepSurfs = [ "concrete", "wood", "metal", "metalgrate", "chainlink", "duct", "grass", "mud", "sand", "dirt", "tile", "gravel", "slosh" ];
			foreach ( var surf in hl2StepSurfs )
			{
				for ( int i = 1; i <= 4; i++ )
					queue.Add( $"mount://gmod/sound/player/footsteps/{surf}{i}.wav.vsnd" );
			}
			for ( int i = 1; i <= 6; i++ ) queue.Add( $"mount://gmod/sound/player/footsteps/snow{i}.wav.vsnd" );
			for ( int i = 1; i <= 8; i++ ) queue.Add( $"mount://gmod/sound/player/footsteps/wade{i}.wav.vsnd" );

			const int batchSize = 16;
			int queuedInBatch = 0;
			foreach ( var path in queue )
			{
				if ( gen != IndexGeneration ) return;
				var resolved = ResolvePath( path );
				if ( string.IsNullOrEmpty( resolved ) ) continue;
				var key = SoundCacheKey( resolved );
				if ( SoundCache.ContainsKey( key ) || SoundFailed.Contains( key ) )
					continue;
				PreloadSound( path );
				queuedInBatch++;
				if ( queuedInBatch >= batchSize )
				{
					queuedInBatch = 0;
					await GameTask.Delay( 20 );
				}
			}
		}
		catch { }
	}

	public static bool TryPlayMountedSound( string canonical, Vector3? pos, float volume, float pitch, float distance = 2200f, bool sordinHandled = false )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return false;
		if ( !float.IsFinite( volume ) || volume <= 0.0005f ) return false;
		if ( !float.IsFinite( pitch ) ) pitch = 1f;
		if ( !float.IsFinite( distance ) ) distance = 2200f;

		var resolved = ResolvePath( canonical );
		if ( string.IsNullOrEmpty( resolved ) ) return false;
		var key = SoundCacheKey( resolved );
		if ( SoundFailed.Contains( key ) ) return false;

		// Exact headphones1 (MSA Sordin Supreme) active noise compression (cl_utility.lua:457-504, sh_armorstuff.lua:554-556):
		// NormalizeSnd = {0.75, 0.2}, VolumeAdd = 0.2, SoundlevelAdd = +15 dB (~1.85x reach on ALL 3D sounds while alive).
		var localPly = ZPlayer.Local;
		if ( pos.HasValue && localPly.IsValid() && (localPly.Organism?.Alive ?? false) && localPly.Armor.IsValid()
			&& (string.Equals( localPly.Armor.EarsId, "headphones1", StringComparison.OrdinalIgnoreCase ) || localPly.Armor.MutesTinnitus) )
		{
			distance *= 1.85f;
			if ( !sordinHandled )
			{
				if ( volume > 0.75f ) volume = 0.2f;
				else volume = MathF.Min( volume + 0.2f, 1.0f );
			}
		}

		if ( SoundCache.TryGetValue( key, out var sf ) && sf is not null && sf.IsValid )
		{
			var h = Sound.PlayFile( sf );
			if ( h.IsValid() )
			{
				if ( pos.HasValue )
				{
					var gameMixer = Sandbox.Audio.Mixer.FindMixerByName( "Game" );
					if ( gameMixer is not null ) h.TargetMixer = gameMixer;
					h.Position = pos.Value;
					h.ListenLocal = false;
					h.SpacialBlend = 1f;
					h.DistanceAttenuation = true;
					float effDist = MathF.Max( 120f, distance );
					h.Distance = effDist;
					h.MinDistance = Math.Clamp( effDist * 0.045f, 36f, 420f );
					h.FalloffMode = SoundFalloffMode.Physical;
					// Prevent own point-blank weapon/item sounds near walls from falsely self-occluding
					var cam = Game.ActiveScene?.Camera;
					bool pointBlankSelf = cam.IsValid() && pos.Value.DistanceSquared( cam.WorldPosition ) < 48f * 48f;
					h.Occlusion = !pointBlankSelf;
				}
				else
				{
					h.ListenLocal = true;
				}
				h.Volume = Math.Clamp( volume, 0f, 4f );
				h.Pitch = Math.Clamp( pitch, 0.05f, 4f );
				return true;
			}
		}
		else
		{
			PreloadSound( canonical );
		}
		return false;
	}

	/// <summary>
	/// Immediately plays a cached 2D mounted sound and returns its SoundHandle (null if not yet cached).
	/// </summary>
	public static SoundHandle TryPlayMountedSound2DHandle( string canonical, float volume, float pitch = 1f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return null;
		if ( !float.IsFinite( volume ) || volume <= 0.0005f ) return null;
		if ( !float.IsFinite( pitch ) ) pitch = 1f;

		var resolved = ResolvePath( canonical );
		if ( string.IsNullOrEmpty( resolved ) ) return null;
		var key = SoundCacheKey( resolved );
		if ( SoundFailed.Contains( key ) ) return null;

		if ( SoundCache.TryGetValue( key, out var sf ) && sf is not null && sf.IsValid )
		{
			var h = Sound.PlayFile( sf );
			if ( h.IsValid() )
			{
				h.ListenLocal = true;
				h.Volume = Math.Clamp( volume, 0f, 4f );
				h.Pitch = Math.Clamp( pitch, 0.05f, 4f );
				return h;
			}
		}
		else
		{
			PreloadSound( canonical );
		}
		return null;
	}

	/// <summary>
	/// Loads a mounted sound file asynchronously if needed, then plays it 2D only if shouldStillPlay() still returns true.
	/// Prevents cold-cache misses from falling back to an unrelated mode sound while cancelling stale mode transitions.
	/// </summary>
	public static async Task<SoundHandle> LoadAndPlayMountedSound2DAsync( string canonical, float volume, float pitch, Func<bool> shouldStillPlay )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return null;
		if ( !float.IsFinite( volume ) || volume <= 0.0005f ) return null;
		if ( !float.IsFinite( pitch ) ) pitch = 1f;

		var resolved = ResolvePath( canonical );
		if ( string.IsNullOrEmpty( resolved ) ) return null;
		var key = SoundCacheKey( resolved );
		if ( SoundFailed.Contains( key ) ) return null;

		SoundFile sf = null;
		if ( !SoundCache.TryGetValue( key, out sf ) || sf is null || !sf.IsValid )
		{
			try
			{
				sf = SoundFile.Load( resolved );
				if ( sf is not null )
				{
					await sf.LoadAsync();
					if ( sf.IsValid ) SoundCache[key] = sf;
					else { SoundFailed.Add( key ); return null; }
				}
				else
				{
					SoundFailed.Add( key );
					return null;
				}
			}
			catch
			{
				SoundFailed.Add( key );
				return null;
			}
		}

		await GameTask.MainThread();
		if ( shouldStillPlay is not null && !shouldStillPlay() ) return null;
		if ( sf is null || !sf.IsValid ) return null;

		var h = Sound.PlayFile( sf );
		if ( h.IsValid() )
		{
			h.ListenLocal = true;
			h.Volume = Math.Clamp( volume, 0f, 4f );
			h.Pitch = Math.Clamp( pitch, 0.05f, 4f );
			return h;
		}
		return null;
	}

	public static bool TryPlayOverride( string soundEventPath, Vector3? pos, float volume, float pitch )
	{
		EnsureIndexed();
		if ( BundledPaths.Count == 0 && !IsGModMounted && !IsCssMounted && !IsHl2Mounted ) return false;
		if ( string.IsNullOrEmpty( soundEventPath ) ) return false;

		if ( soundEventPath == ZSounds.BoneCrack && ZGModAssets.BoneCracks.Length > 0 )
		{
			var pick = Game.Random.FromArray( ZGModAssets.BoneCracks );
			if ( TryPlayMountedSound( pick, pos, volume, pitch ) ) return true;
		}
		if ( ZGModAssets.SoundOverrides.TryGetValue( soundEventPath, out var canonical ) )
			return TryPlayMountedSound( canonical, pos, volume, pitch );
		return false;
	}

	public static bool PlayRandomMountedSound( string[] candidates, Vector3? pos, float volume, float pitch = 1f, float distance = 2200f )
	{
		if ( candidates is null || candidates.Length == 0 ) return false;
		return TryPlayMountedSound( Game.Random.FromArray( candidates ), pos, volume, pitch, distance );
	}

	private static bool PlayRandomResolvedSound( string[] candidates, Vector3? pos, float volume, float pitch = 1f, float distance = 2200f )
	{
		if ( candidates is null || candidates.Length == 0 ) return false;
		int start = Game.Random.Int( 0, candidates.Length - 1 );
		for ( int offset = 0; offset < candidates.Length; offset++ )
		{
			var pick = candidates[(start + offset) % candidates.Length];
			if ( !string.IsNullOrEmpty( ResolvePath( pick ) ) )
				return TryPlayMountedSound( pick, pos, volume, pitch, distance );
		}
		return false;
	}

	/// <summary>
	/// Resolves Source SoundScript names (e.g. Flesh.ImpactHard, SolidMetal.ImpactHard, Canister.ImpactHard,
	/// GlassBottle.ImpactHard, Plastic_Box.ImpactHard, Concrete.ImpactHard, Wood.ImpactHard) or raw Source sound paths.
	/// </summary>
	public static bool TryPlaySoundScript( string nameOrPath, Vector3 pos, float vol, float pitch, float distance = 2200f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( nameOrPath ) ) return false;
		EnsureIndexed();
		if ( BundledPaths.Count == 0 && !IsGModMounted && !IsCssMounted && !IsHl2Mounted ) return false;

		var trimmed = nameOrPath.Trim();
		if ( SoundScriptTable.TryGetValue( trimmed, out var candidates ) )
			return PlayRandomResolvedSound( candidates, pos, vol, pitch, distance );

		var canonical = NormalizeSoundCanonical( trimmed );
		if ( !string.IsNullOrEmpty( canonical ) )
			return TryPlayMountedSound( canonical, pos, vol, pitch, distance );
		return false;
	}

	/// <summary>
	/// Plays gender-aware Z-City organism vocalizations:
	/// 0=pain, 1=cough, 2=bloodCough, 3=sneeze, 4=wheeze, 5=drown, 6=freeze, 7=burn,
	/// 8=laugh, 9=hungry, 10=burp, 11=fart, 12=agonal, 13=inhale, 14=exhale.
	/// </summary>
	public static bool TryPlayVocal( int kind, Vector3 pos, bool isFemale = false, float pitchMul = 1f )
	{
		EnsureIndexed();
		if ( BundledPaths.Count == 0 && !IsGModMounted && !IsHl2Mounted && !IsCssMounted ) return false;
		float pitch = Game.Random.Float( 0.92f, 1.08f ) * (float.IsFinite( pitchMul ) ? pitchMul : 1f);

		const float vocalDist = 1400f;
		switch ( kind )
		{
			case 1: return PlayRandomResolvedSound( isFemale ? VocalFemaleCoughs : ZGModAssets.MaleCoughs, pos, 0.65f, pitch, vocalDist );
			case 2: return PlayRandomResolvedSound( isFemale ? VocalFemaleBloodCoughs : VocalMaleBloodCoughs, pos, 0.72f, pitch, vocalDist );
			case 3: return PlayRandomResolvedSound( isFemale ? VocalFemaleSneezes : VocalMaleSneezes, pos, 0.75f, pitch, vocalDist );
			case 4: return PlayRandomResolvedSound( isFemale ? VocalFemaleWheezes : VocalMaleWheezes, pos, 0.55f, pitch, 1100f );
			case 5: return PlayRandomResolvedSound( VocalHl2Drowns, pos, 0.70f, pitch, vocalDist );
			case 6: return PlayRandomResolvedSound( isFemale ? VocalFemaleFreezing : VocalMaleFreezing, pos, 0.65f, pitch, vocalDist );
			case 7: return PlayRandomResolvedSound( isFemale ? VocalFemaleBurns : VocalMaleBurns, pos, 0.88f, pitch, 1800f );
			case 8: return PlayRandomResolvedSound( isFemale ? VocalFemaleLaughs : VocalMaleLaughs, pos, 0.75f, pitch, vocalDist );
			case 9: return PlayRandomResolvedSound( VocalHungry, pos, 0.55f, pitch, 900f );
			case 10: return TryPlayMountedSound( "mount://gmod/sound/snd_jack_hmcd_burp.wav.vsnd", pos, 0.65f, pitch, 1100f );
			case 11: return TryPlayMountedSound( "mount://gmod/sound/snd_jack_hmcd_fart.wav.vsnd", pos, 0.65f, pitch, 1100f );
			case 12: return PlayRandomResolvedSound( VocalAgonal, pos, 0.65f, pitch, vocalDist );
			case 13: return PlayRandomResolvedSound( isFemale ? VocalInhaleFemale : VocalInhaleMale, pos, 0.55f, pitch, 800f );
			case 14: return PlayRandomResolvedSound( isFemale ? VocalExhaleFemale : VocalExhaleMale, pos, 0.55f, pitch, 800f );
			default: return PlayRandomResolvedSound( isFemale ? VocalFemalePains : ZGModAssets.MalePains, pos, 0.80f, pitch, 1700f );
		}
	}

	public static void PlayWeaponFire( string weaponId, bool suppressed, Vector3 pos, string fallbackSound )
	{
		float vol = suppressed ? 0.65f : 1.0f;
		float pitch = Game.Random.Float( 0.95f, 1.05f );
		if ( !string.IsNullOrEmpty( weaponId ) && ZGModAssets.Weapons.TryGetValue( weaponId, out var a ) )
		{
			var snd = suppressed ? (a.SuppressedSound ?? a.FireSound) : a.FireSound;
			if ( !string.IsNullOrEmpty( snd ) && TryPlayMountedSound( snd, pos, vol, pitch ) )
				return;
		}
		ZMath.PlaySound3D( suppressed ? ZSounds.SuppressedShoot : fallbackSound, pos, vol, pitch );
	}

	private static float _tinnitusFactor;

	public static void ResetTinnitusFactor() => _tinnitusFactor = 0f;

	public static void DecayTinnitusFactor( float dt )
	{
		if ( _tinnitusFactor > 0f )
			_tinnitusFactor = MathF.Max( 0f, _tinnitusFactor - dt * 33f ); // ~0.5 per 66 Hz tick
	}

	/// <summary>Exact homigrad_base EmitShoot (shared.lua:711-781): 16-ray indoor blend, triple-stack, FP/dist layers, tinnitus, speed-of-sound delay.</summary>
	public static void PlayWeaponFireLayered( Scene scene, string weaponId, bool suppressed, Vector3 pos, float force, int pellets, string fallbackSound )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return;
		var cam = scene.Camera;
		float dist = cam.IsValid() ? cam.WorldPosition.Distance( pos ) : 0f;
		var localPly = ZPlayer.Local;
		bool localValid = localPly.IsValid();
		bool localAlive = localValid && (localPly.Organism?.Alive ?? false);
		bool nearDist = dist < 150f || (localValid && localPly.WorldPosition.Distance( pos ) < 150f);
		bool earPro = localAlive && localPly.Armor.IsValid()
			&& (string.Equals( localPly.Armor.EarsId, "headphones1", StringComparison.OrdinalIgnoreCase ) || localPly.Armor.MutesTinnitus);
		float gunshotScale = Math.Clamp( ZConVars.GunshotVolume, 0f, 2f );
		float vol = earPro ? gunshotScale * 0.5f : gunshotScale;

		// Exact 16-ray indoor geometry from shared.lua:737-747:
		// Vector(sin(pi*0.5*i), cos(pi*0.5*i), sin(pi*0.25*j)) * 10000 for i=1..4, j=1..4
		var traceStart = pos + Vector3.Up * 4f;
		int inside = 0;
		for ( int i = 1; i <= 4; i++ )
		{
			float sx = MathF.Sin( MathF.PI * 0.5f * i );
			float cy = MathF.Cos( MathF.PI * 0.5f * i );
			for ( int j = 1; j <= 4; j++ )
			{
				float sz = MathF.Sin( MathF.PI * 0.25f * j );
				var dir = new Vector3( sx, cy, sz );
				var tr = scene.Trace.Ray( traceStart, traceStart + dir * 10000f )
					.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
				if ( tr.Hit && !tr.HasTag( "sky" ) ) inside++;
			}
		}
		float inFrac = inside / 16f;
		float delay = dist / 17836f;

		ZWeaponExactData.TryGet( weaponId ?? "", out var ex );
		bool noWinch = (ex?.NoWinchesterFire ?? false)
			|| string.Equals( weaponId, "weapon_hg_bow", StringComparison.OrdinalIgnoreCase );
		bool pistol = ex?.IsPistol ?? false;
		int numB = Math.Max( pellets, 1 );

		// Exact shooting tinnitus accumulator (shared.lua:763-771)
		if ( ZConVars.ShootTinnitus && nearDist && !suppressed && !earPro )
		{
			if ( localAlive && localPly.PlayerClass != ZPlayerClassId.Combine )
			{
				_tinnitusFactor = MathF.Min( _tinnitusFactor + MathF.Max( force, 0f ) * numB / 3f + inside, 300f );
				if ( _tinnitusFactor > 32f && localPly.Organism.IsValid() )
					localPly.Organism.TriggerLocalTinnitus( _tinnitusFactor / 100f );
			}
		}

		void FireAtDelay( Action act, float d )
		{
			if ( d <= 0.1f ) { act(); return; }
			_ = PlayDelayedAsync( scene, d, act );
		}

		bool loudShot = !suppressed && !ZConVars.QuietShots;

		FireAtDelay( () =>
		{
			if ( !suppressed && !noWinch )
			{
				// Single clean spatialized voice per acoustic layer (prevents 14-voice mixer starvation and detuned HRTF blur)
				float outVol = vol * (1f - inFrac) * (loudShot ? 0.62f : 0.48f);
				float outBasePitch = Math.Clamp( 1f / MathF.Max( force, 1f ) / numB * 5000f, 90f, 150f ) / 100f;
				float outPitch = outBasePitch * Game.Random.Float( 0.95f, 1.05f );
				if ( outVol > 0.02f )
					TryPlayMountedSound( "mount://gmod/sound/rifle_win1892/win1892_fire_01.wav.vsnd", pos, outVol, outPitch, 6200f, sordinHandled: earPro );

				float inVol = vol * inFrac * (loudShot ? 0.52f : 0.40f);
				if ( inVol > 0.02f )
				{
					float inPitchHi = 1.42f * Game.Random.Float( 0.95f, 1.05f );
					float inPitchLo = 0.82f * Game.Random.Float( 0.95f, 1.05f );
					TryPlayMountedSound( "mount://gmod/sound/zcitysnd/sound/weapons/firearms/hndg_colt1911/colt_1911_fire1.wav.vsnd", pos, inVol, inPitchHi, 3400f, sordinHandled: earPro );
					TryPlayMountedSound( "mount://gmod/sound/zcitysnd/sound/weapons/firearms/hndg_colt1911/colt_1911_fire1.wav.vsnd", pos, inVol * 0.85f, inPitchLo, 3400f, sordinHandled: earPro );
					if ( ZConVars.GoProMode || ZConVars.DistortedSounds )
						TryPlayMountedSound( "mount://gmod/sound/grenades/grenade_flash_start_indoor_distant.wav.vsnd", pos, inVol * 0.72f, 0.8f * Game.Random.Float( 0.95f, 1.05f ), 3600f, sordinHandled: earPro );
				}

				float shotVol = vol * (loudShot ? 0.48f : 0.36f);
				float shotPitch = 1.5f * Game.Random.Float( 0.95f, 1.05f );
				TryPlayMountedSound( "mount://gmod/sound/weapons/shoot/shot1.wav.vsnd", pos, shotVol, shotPitch, 3600f, sordinHandled: earPro );
			}

			ZSoundSpec? chosen = suppressed
				? ((nearDist && ex?.SuppressedSoundFP is not null) ? ex.SuppressedSoundFP : ex?.SuppressedSound)
				: ((nearDist && ex?.SoundFP is not null) ? ex.SoundFP : ex?.Sound);
			string mainPath = NormalizeSoundCanonical( chosen?.Path );
			if ( string.IsNullOrEmpty( mainPath ) && suppressed )
				mainPath = pistol ? "mount://gmod/sound/homigrad/weapons/pistols/sil.wav.vsnd" : "mount://gmod/sound/m4a1/m4a1_suppressed_fp.wav.vsnd";
			// Client PlaySnd (shared.lua:449,457,774-776) always uses 100 + random(-5,5) pitch (ignores server PitchMin/PitchMax)
			float mainPitch = Game.Random.Float( 0.95f, 1.05f );
			float mainVol = vol * (suppressed ? 0.65f : (loudShot ? 0.88f : 0.72f));
			bool played = false;
			if ( !string.IsNullOrEmpty( mainPath ) )
				played = TryPlayMountedSound( mainPath, pos, mainVol, mainPitch, suppressed ? 1800f : 6200f, sordinHandled: earPro );
			if ( !played )
				PlayWeaponFire( weaponId, suppressed, pos, fallbackSound );
		}, delay );

		// Exact PlaySndDist (shared.lua:483-513, 778-780):
		// Never plays when suppressed or when DistSound is omitted/empty (p22, taser, crossbow)
		string distRaw = ex is not null ? ex.DistSound : (!noWinch ? "m4a1/m4a1_dist.wav" : null);
		if ( !suppressed && !string.IsNullOrEmpty( distRaw ) )
		{
			string dp = NormalizeSoundCanonical( distRaw );
			if ( !string.IsNullOrEmpty( dp ) )
			{
				var skyOrigin = pos + Vector3.Up * 72f;
				var upTr = scene.Trace.Ray( skyOrigin, skyOrigin + Vector3.Up * 10000f )
					.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
				bool skyVisible = !upTr.Hit || upTr.HasTag( "sky" );
				float roomMul = skyVisible ? 1.0f : 0.7f;
				float closeAtten = dist < 300f ? Math.Clamp( 0.35f + 0.65f * (dist / 300f), 0.35f, 1f ) : 1f;
				float dVol = earPro
					? (0.2f * gunshotScale * roomMul * closeAtten)
					: (vol * roomMul * 0.65f * closeAtten);
				float dDist = 16000f * roomMul;
				FireAtDelay( () =>
				{
					float dpitch = dist > 1000f ? Math.Clamp( 100f - dist / 1000f, 75f, 92f ) / 100f : 0.9f;
					TryPlayMountedSound( dp, pos, dVol, dpitch, dDist, sordinHandled: earPro );
				}, delay );
			}
		}
	}

	private static async Task PlayDelayedAsync( Scene scene, float seconds, Action act )
	{
		try
		{
			await GameTask.DelaySeconds( Math.Clamp( seconds, 0.01f, 3.5f ) );
			if ( !scene.IsValid() || scene != Game.ActiveScene ) return;
			act();
		}
		catch { }
	}
}

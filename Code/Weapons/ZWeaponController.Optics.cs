namespace ZCity;

/// <summary>
/// Step 4: True Picture-in-Picture (PiP) RT scopes, infinity-collimated zero-parallax holographic lenses,
/// auto-equipped rail mounts (mount3/mount4), dual backup optics (optic8 HAMR DeltaPoint / optic14 ELCAN),
/// stock-ironsight bodygroup removal, and suppressor heat glow (cl_optics.lua, sh_attachment.lua).
/// </summary>
public sealed partial class ZWeaponController
{
	private const int ScopeRtSize = 384;
	private const float ScopeVirtualSize = 512f;
	private const string RtScopeShaderPath = "shaders/zcity_rt_scope.shader";
	private const string HoloLensShaderPath = "shaders/zcity_holo_lens.shader";

	// Tunable at runtime if RT color space needs flip on a given GPU/engine build
	public static bool ScopeRtApplySrgbToLinear { get; set; } = true;

	private static Shader _rtScopeShader;
	private static Shader _holoLensShader;
	private static float _nextOpticShaderTry = -10f;
	private static int _opticTexGen = -1;
	private static readonly Dictionary<string, Texture> OpticTexCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> OpticTexLoading = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> OpticTexFailed = new( StringComparer.OrdinalIgnoreCase );

	private readonly record struct BuiltinScopeSpec(
		string PreferredMat,
		int FallbackSlot,
		string ReticleMat,
		string ScopeMat,
		Vector3 LocalScopePos,
		float ScopeBlackout,
		float BlackoutSize,
		float ReticleSize,
		float ReticleRot,
		bool Sfp,
		float FovMin,
		float FovMax );

	// Exact zcity-src SWEP.scopedef = true built-in RT scopes (weapon_combinesniper.lua, weapon_hg_crossbow.lua)
	private static readonly Dictionary<string, BuiltinScopeSpec> BuiltinScopeSpecs = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_combinesniper"] = new(
			PreferredMat: "huyhuy",
			FallbackSlot: -1,
			ReticleMat: "decals/perekrestie6.png",
			ScopeMat: "decals/scope.png",
			LocalScopePos: new Vector3( -30f, 0.1f, 3.9f ),
			ScopeBlackout: 700f,
			BlackoutSize: 3100f,
			ReticleSize: 4200f,
			ReticleRot: 0f,
			Sfp: false,
			FovMin: 10f,
			FovMax: 20f ),
		["weapon_hg_crossbow"] = new(
			PreferredMat: "arc9/rt",
			FallbackSlot: 2, // weapon_hg_crossbow.lua:227 model:SetSubMaterial(2, "effects/arc9/rt")
			ReticleMat: "vgui/arc9_eft_shared/reticles/scope_30mm_march_tactical_3-24x42_marks.png",
			ScopeMat: "decals/scope.png",
			LocalScopePos: new Vector3( -14f, -0.365f, 2.39f ),
			ScopeBlackout: 330f,
			BlackoutSize: 3100f,
			ReticleSize: 4200f,
			ReticleRot: 0f,
			Sfp: false,
			FovMin: 6f,
			FovMax: 15f ),
	};

	private GameObject _scopeCamGo;
	private CameraComponent _scopeCam;
	private Texture _scopeRt;
	private Material _scopeMat;
	private Material _holoMat;
	private Material _dualHoloMat;
	private Material _internalHoloMat;

	private GameObject _attMountGo;
	private ModelRenderer _attMountMr;
	private GameObject _attMountExGo;
	private ModelRenderer _attMountExMr;
	private GameObject _attDualHoloGo;
	private ModelRenderer _attDualHoloMr;
	private ModelRenderer _attSightMrCached;
	private GameObject _attSightMrOwner;
	private ModelRenderer _attBarrelMrCached;
	private GameObject _attBarrelMrOwner;
	private bool _barrelTintDirty;
	private GameObject _internalHoloGo;
	private ModelRenderer _internalHoloMr;
	private GameObject _attFlashlightGo;
	private SpotLight _opticFlashlight;
	private string _activeMountId = "";
	private string _activeMountType = "";
	private string _activeMountExOpticId = "";
	private string _activeDualHoloOpticId = "";
	private string _lastBoundsWeaponId;
	private string _lastBoundsOpticId;
	private string _lastHeatWeaponId;
	private string _lastHeatBarrelId;
	private bool _lastHeatIsSuppressor;
	private readonly List<int> _hiddenSubMatSlots = new();

	// Exact sh_attachment.lua removehuy submaterial slots hidden when an optic is mounted
	// (c_krissv.mdl binary MDL verified: [6]=irons_diff iron sights, [8]=kriss_barrel_dm barrel!)
	private static readonly Dictionary<string, int[]> OpticRemoveSubMaterials = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_ar15"] = [ 1 ],
		["weapon_m4a1"] = [ 1 ],
		["weapon_ar_pistol"] = [ 1 ],
		["weapon_m98b"] = [ 1, 2 ],
		["weapon_vector"] = [ 6 ],
	};

	// Exact sh_attachment.lua "empty" sight submaterials applied when NO optic is mounted
	private static readonly Dictionary<string, Dictionary<int, string>> OpticEmptySubMaterials = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_ar15"] = new() { [1] = "null" },
		["weapon_m4a1"] = new() { [1] = "null" },
		["weapon_ar_pistol"] = new() { [1] = "null" },
		["weapon_m98b"] = new() { [1] = "null", [2] = "null" },
	};

	// Exact sh_weaponatts.lua attdata.mount (mountex) scope rings / risers / front sights
	private static readonly Dictionary<string, (string Model, Vector3 Pos, Angles Ang)> OpticExtraMounts = new( StringComparer.OrdinalIgnoreCase )
	{
		["holo15"] = ( "models/weapons/arc9/darsu_eft/mods/mount_all_sig_romeo_4_base_weaver.mdl", new Vector3( 0.2f, 0f, -0.78f ), Angles.Zero ),
		["holo17"] = ( "models/arc9zcity_eft_Shared/mount/eft_mount_ta51.mdl", new Vector3( -0.9f, 0f, -0.05f ), new Angles( 0f, -180f, 0f ) ),
		["optic2"] = ( "models/weapons/arc9/darsu_eft/mods/mount_all_geissele_super_precision.mdl", new Vector3( -3f, 0f, -1.5f ), Angles.Zero ),
		["optic5"] = ( "models/weapons/arc9/darsu_eft/mods/mount_all_geissele_super_precision.mdl", new Vector3( -3f, 0f, -1.6f ), Angles.Zero ),
		["optic6"] = ( "models/weapons/arc9/darsu_eft/mods/mount_all_lobaev_dvl.mdl", new Vector3( -1.8f, 0f, -1.5f ), Angles.Zero ),
		["optic9"] = ( "models/arc9zcity_eft_Shared/mount/eft_mount_ta51.mdl", new Vector3( -0.9f, 0f, -0.05f ), new Angles( 0f, -180f, 0f ) ),
		["optic12"] = ( "models/weapons/arc9_eft_shared/atts/mounts/mount_dovetail_sag_bit_bracket.mdl", new Vector3( -2f, 1f, -1.5f ), new Angles( 15f, 90f, 0f ) ),
		["ironsight1"] = ( "models/weapons/arc9_eft_shared/atts/ironsight/eft_frontsight_mbus.mdl", new Vector3( 11.5f, 0f, 0f ), new Angles( 0f, 180f, 0f ) ),
		["ironsight4"] = ( "models/weapons/arc9_eft_shared/atts/ironsight/eft_frontsight_mbus.mdl", new Vector3( 10f, 0f, 0f ), new Angles( 0f, 180f, 0f ) ),
	};

	private int _sightRtSlot = -1;
	private int _sightHoloSlot = -1;
	private int _dualHoloSlot = -1;
	private int _builtinRtSlot = -1;
	private string _builtinRtWeaponId = "";
	private Model _builtinRtModel;
	private bool _builtinMatApplied;
	private bool _sightMatApplied;
	private bool _dualMatApplied;

	private float _suppressorHeat;
	private float _prevSuppressorHeat;
	private float _lastHeatRiseTime = -10f;
	private float _dualUpViewLerp;
	private float _displayOpticFov = 12f;

	public Texture ScopeRenderTarget => _scopeRt;
	public float ScopeCameraFov => _scopeCam.IsValid() ? _scopeCam.FieldOfView : 0f;
	public bool ScopeCameraEnabled => _scopeCam.IsValid() && _scopeCam.Enabled;

	partial void OnControllerDisabledCleanup();

	protected override void OnDisabled()
	{
		OnControllerDisabledCleanup();
		if ( _scopeCam.IsValid() ) _scopeCam.Enabled = false;
		if ( _attFlashlight.IsValid() ) _attFlashlight.Enabled = false;
		if ( _opticFlashlight.IsValid() ) _opticFlashlight.Enabled = false;
		if ( _internalHoloGo.IsValid() ) _internalHoloGo.Enabled = false;
	}

	private static void EnsureOpticShaders()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( _rtScopeShader is not null && _holoLensShader is not null ) return;
		if ( Time.Now < _nextOpticShaderTry ) return;
		_nextOpticShaderTry = Time.Now + 2f;
		if ( _rtScopeShader is null )
		{
			try { _rtScopeShader = Shader.Load( RtScopeShaderPath ); } catch { }
		}
		if ( _holoLensShader is null )
		{
			try { _holoLensShader = Shader.Load( HoloLensShaderPath ); } catch { }
		}
	}

	private static string ResolveOpticTexturePath( string raw )
	{
		if ( string.IsNullOrWhiteSpace( raw ) ) return null;
		string clean = raw.Trim().Replace( '\\', '/' ).TrimStart( '/' );
		if ( clean.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) )
			clean = clean.Substring( "materials/".Length );

		string[] candidates = clean.EndsWith( ".png", StringComparison.OrdinalIgnoreCase )
			? [
				"mount://gmod/materials/" + clean,
				"mount://gmod/materials/" + clean + ".vtex",
				"mount://gmod/materials/" + clean[..^4] + ".vtf.vtex",
				"mount://gmod/materials/" + clean[..^4] + ".vmt.vmat"
			]
			: clean.EndsWith( ".vtf", StringComparison.OrdinalIgnoreCase )
			? [
				"mount://gmod/materials/" + clean + ".vtex",
				"mount://gmod/materials/" + clean,
				"mount://gmod/materials/" + clean[..^4] + ".png",
				"mount://gmod/materials/" + clean[..^4] + ".vmt.vmat"
			]
			: [
				"mount://gmod/materials/" + clean + ".vtf.vtex",
				"mount://gmod/materials/" + clean + ".png",
				"mount://gmod/materials/" + clean + ".png.vtex",
				"mount://gmod/materials/" + clean + ".vmt.vmat"
			];

		foreach ( var c in candidates )
		{
			var r = ZGModContent.ResolvePath( c );
			if ( !string.IsNullOrEmpty( r ) ) return r;
		}
		return null;
	}

	private static Texture GetOrLoadOpticTexture( string raw )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( raw ) ) return null;
		int gen = ZGModContent.IndexGeneration;
		if ( gen != _opticTexGen )
		{
			_opticTexGen = gen;
			OpticTexFailed.Clear();
		}
		if ( OpticTexCache.TryGetValue( raw, out var cached ) ) return cached;
		if ( OpticTexFailed.Contains( raw ) || !OpticTexLoading.Add( raw ) ) return null;

		string resolved = ResolveOpticTexturePath( raw );
		if ( string.IsNullOrEmpty( resolved ) )
		{
			OpticTexLoading.Remove( raw );
			OpticTexFailed.Add( raw );
			return null;
		}
		_ = LoadOpticTextureAsync( raw, resolved );
		return null;
	}

	private static async Task LoadOpticTextureAsync( string key, string resolved )
	{
		try
		{
			if ( resolved.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) )
			{
				var mat = await Material.LoadAsync( resolved );
				var tex = mat?.GetTexture( "g_tColor" ) ?? mat?.FirstTexture;
				if ( tex is not null ) { OpticTexCache[key] = tex; return; }
			}
			else
			{
				var tex = await Texture.LoadAsync( resolved, false );
				if ( tex is not null ) { OpticTexCache[key] = tex; return; }
			}
			OpticTexFailed.Add( key );
		}
		catch
		{
			OpticTexFailed.Add( key );
		}
		finally
		{
			OpticTexLoading.Remove( key );
		}
	}

	private void DestroyExtraAttachments( bool resetMainSight = true )
	{
		if ( _attMountGo.IsValid() ) _attMountGo.Destroy();
		if ( _attMountExGo.IsValid() ) _attMountExGo.Destroy();
		if ( _attDualHoloGo.IsValid() ) _attDualHoloGo.Destroy();
		if ( _attFlashlightGo.IsValid() ) _attFlashlightGo.Destroy();
		_attMountGo = null;
		_attMountMr = null;
		_attMountExGo = null;
		_attMountExMr = null;
		_attDualHoloGo = null;
		_attDualHoloMr = null;
		_attFlashlightGo = null;
		_opticFlashlight = null;
		_activeMountId = "";
		_activeMountType = "";
		_activeMountExOpticId = "";
		_activeDualHoloOpticId = "";
		_dualHoloSlot = -1;
		_dualMatApplied = false;
		if ( resetMainSight )
		{
			if ( _internalHoloGo.IsValid() ) _internalHoloGo.Destroy();
			_internalHoloGo = null;
			_internalHoloMr = null;
			_attSightMrCached = null;
			_attSightMrOwner = null;
			_attBarrelMrCached = null;
			_attBarrelMrOwner = null;
			_barrelTintDirty = false;
			_hiddenSubMatSlots.Clear();
			_sightRtSlot = -1;
			_sightHoloSlot = -1;
			_sightMatApplied = false;
			_builtinRtSlot = -1;
			_builtinRtWeaponId = "";
			_builtinRtModel = null;
			_builtinMatApplied = false;
			_dualUpViewLerp = 0f;
			HasLivePiPScope = false;
			HasLiveHoloLens = false;
			if ( _scopeCam.IsValid() ) _scopeCam.Enabled = false;
		}
	}

	private void CleanupOpticResources()
	{
		DestroyExtraAttachments();
		if ( _scopeCam.IsValid() )
		{
			_scopeCam.Enabled = false;
			_scopeCam.RenderTarget = null;
		}
		if ( _scopeCamGo.IsValid() ) _scopeCamGo.Destroy();
		_scopeCamGo = null;
		_scopeCam = null;
		try { _scopeMat?.ReleaseCopy(); } catch { }
		try { _holoMat?.ReleaseCopy(); } catch { }
		try { _dualHoloMat?.ReleaseCopy(); } catch { }
		try { _internalHoloMat?.ReleaseCopy(); } catch { }
		_scopeMat = null;
		_holoMat = null;
		_dualHoloMat = null;
		_internalHoloMat = null;
		try { _scopeRt?.Dispose(); } catch { }
		_scopeRt = null;
	}

	private void EnsureScopeResources( ZPlayer ply )
	{
		if ( Application.IsDedicatedServer || !ply.IsValid() ) return;
		EnsureOpticShaders();

		if ( _scopeRt is null && ply.IsLocalHuman )
		{
			try
			{
				_scopeRt = Texture.CreateRenderTarget( $"zcity_scope_rt_{GameObject.Id}", ImageFormat.RGBA8888, new Vector2( ScopeRtSize, ScopeRtSize ) );
			}
			catch { _scopeRt = null; }
		}

		if ( !_scopeCamGo.IsValid() && ply.IsLocalHuman && _scopeRt is not null )
		{
			_scopeCamGo = new GameObject( true, "ZScopeCamera" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
			_scopeCam = _scopeCamGo.AddComponent<CameraComponent>();
			_scopeCam.IsMainCamera = false;
			_scopeCam.Priority = -10;
			_scopeCam.ZNear = 1f;
			_scopeCam.ZFar = 8000f;
			_scopeCam.FovAxis = CameraComponent.Axis.Vertical;
			_scopeCam.FieldOfView = 15f;
			_scopeCam.BackgroundColor = Color.Black;
			_scopeCam.RenderTarget = _scopeRt;
			_scopeCam.RenderExcludeTags.Add( "localweapon" );
			_scopeCam.RenderExcludeTags.Add( "localplayerbody" );
			_scopeCam.Enabled = false;
		}

		if ( _scopeMat is null && _rtScopeShader is not null )
		{
			try
			{
				_scopeMat = Material.Create( $"zcity_rt_{GameObject.Id}", _rtScopeShader );
				if ( _scopeRt is not null ) _scopeMat.Set( "ScopeRT", _scopeRt );
			}
			catch { _scopeMat = null; }
		}
		else if ( _scopeMat is not null && _scopeRt is not null )
		{
			_scopeMat.Set( "ScopeRT", _scopeRt );
		}
	}

	private void EnsureHoloMaterial( ref Material slotMat, string tag )
	{
		if ( slotMat is not null || Application.IsDedicatedServer ) return;
		EnsureOpticShaders();
		if ( _holoLensShader is not null )
		{
			try { slotMat = Material.Create( $"zcity_holo_{tag}_{GameObject.Id}", _holoLensShader ); }
			catch { slotMat = null; }
		}
	}

	private static int FindRtLensSlot( ModelRenderer mr, string preferredRtMat )
	{
		if ( !mr.IsValid() || mr.Model is null ) return -1;
		int cnt = mr.Materials.Count;
		string pref = (preferredRtMat ?? "").Replace( '\\', '/' );
		for ( int i = 0; i < cnt; i++ )
		{
			var n = (mr.Materials.GetOriginal( i )?.Name ?? "").Replace( '\\', '/' );
			if ( string.IsNullOrEmpty( n ) ) continue;
			if ( !string.IsNullOrEmpty( pref ) && n.Contains( pref, StringComparison.OrdinalIgnoreCase ) ) return i;
			if ( n.Contains( "arc9/rt", StringComparison.OrdinalIgnoreCase ) || n.Contains( "huyhuy", StringComparison.OrdinalIgnoreCase ) || n.Contains( "rtglass", StringComparison.OrdinalIgnoreCase ) || n.Contains( "rt_lens", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}
		for ( int i = 0; i < cnt; i++ )
		{
			var n = (mr.Materials.GetOriginal( i )?.Name ?? "").Replace( '\\', '/' );
			if ( string.IsNullOrEmpty( n ) ) continue;
			if ( n.EndsWith( "/rt", StringComparison.OrdinalIgnoreCase ) || n.EndsWith( "/rt.vmat", StringComparison.OrdinalIgnoreCase ) || n.Equals( "rt", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}
		return -1;
	}

	private static int FindHoloLensSlot( ModelRenderer mr, string preferredHoloTex )
	{
		if ( !mr.IsValid() || mr.Model is null ) return -1;
		int cnt = mr.Materials.Count;
		string pref = (preferredHoloTex ?? "").Replace( '\\', '/' );
		for ( int i = 0; i < cnt; i++ )
		{
			var n = (mr.Materials.GetOriginal( i )?.Name ?? "").Replace( '\\', '/' );
			if ( string.IsNullOrEmpty( n ) ) continue;
			if ( !string.IsNullOrEmpty( pref ) && n.Contains( pref, StringComparison.OrdinalIgnoreCase ) ) return i;
			if ( n.Contains( "transparent_glass", StringComparison.OrdinalIgnoreCase ) || n.Contains( "_lense", StringComparison.OrdinalIgnoreCase ) || n.Contains( "/lense", StringComparison.OrdinalIgnoreCase ) || n.Contains( "linza", StringComparison.OrdinalIgnoreCase ) || n.Contains( "optic_glass", StringComparison.OrdinalIgnoreCase ) || n.Contains( "lens_glass", StringComparison.OrdinalIgnoreCase ) || n.Contains( "reddot", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}
		for ( int i = 0; i < cnt; i++ )
		{
			var n = (mr.Materials.GetOriginal( i )?.Name ?? "").Replace( '\\', '/' );
			if ( string.IsNullOrEmpty( n ) ) continue;
			if ( n.Contains( "lens", StringComparison.OrdinalIgnoreCase ) || n.Contains( "glass", StringComparison.OrdinalIgnoreCase ) )
				return i;
		}
		// Exact sh_attachment.lua:351 convention: 2-material holo sights use slot 0 = body, slot 1 = glass
		return cnt == 2 ? 1 : -1;
	}

	private static void ApplyAttachmentSubMaterials( ModelRenderer mr, ZAttachmentExact ex )
	{
		if ( !mr.IsValid() || mr.Model is null || ex?.SubMaterials is null || ex.SubMaterials.Count == 0 ) return;
		bool changed = false;
		foreach ( var kv in ex.SubMaterials )
		{
			if ( kv.Key < 0 || kv.Key >= mr.Materials.Count || string.IsNullOrEmpty( kv.Value ) ) continue;
			var mat = string.Equals( kv.Value, "null", StringComparison.OrdinalIgnoreCase )
				? ZGModContent.GetInvisibleMaterial()
				: ZGModContent.ResolveMaterial( "mount://gmod/materials/" + kv.Value.TrimStart( '/' ) + ".vmt.vmat" );
			if ( mat is not null ) { mr.Materials.SetOverride( kv.Key, mat ); changed = true; }
		}
		if ( changed ) mr.Materials.Apply();
	}

	private void OnAttachmentModelLoaded( string name, string attId, ModelRenderer mr )
	{
		if ( !mr.IsValid() || mr.Model is null || Application.IsDedicatedServer ) return;
		if ( !ZAttachmentExactData.TryGet( attId, out var ex ) ) return;

		ApplyAttachmentSubMaterials( mr, ex );

		if ( name == "Att_Sight" )
		{
			_sightRtSlot = -1;
			_sightHoloSlot = -1;
			_sightMatApplied = false;
			if ( ex.IsOptic )
			{
				_sightRtSlot = FindRtLensSlot( mr, ex.RtMat );
				// Exact sh_weaponatts.lua:836 (optic13 NPZ PAG-17 uses SetSubMaterial(1, "effects/arc9/rt"))
				if ( _sightRtSlot < 0 && string.Equals( attId, "optic13", StringComparison.OrdinalIgnoreCase ) && mr.Materials.Count > 1 )
					_sightRtSlot = 1;
				if ( _sightRtSlot >= 0 )
				{
					_ = GetOrLoadOpticTexture( ex.ReticleMat );
					_ = GetOrLoadOpticTexture( string.IsNullOrEmpty( ex.ScopeMat ) ? "decals/scope.png" : ex.ScopeMat );
				}
			}
			else if ( !string.IsNullOrEmpty( ex.HoloTex ) || !string.IsNullOrEmpty( ex.HoloMat ) )
			{
				_sightHoloSlot = FindHoloLensSlot( mr, ex.HoloTex );
				if ( _sightHoloSlot >= 0 ) _ = GetOrLoadOpticTexture( ex.HoloMat );
			}
			TryApplySightOverrides( Player );
		}
		else if ( name == "Att_DualHolo" )
		{
			_dualHoloSlot = FindHoloLensSlot( mr, "transparent_glass" );
			if ( _dualHoloSlot < 0 && mr.Materials.Count > 1 ) _dualHoloSlot = 1;
			_dualMatApplied = false;
			if ( !string.IsNullOrEmpty( ex.HoloMat ) ) _ = GetOrLoadOpticTexture( ex.HoloMat );
			TryApplySightOverrides( Player );
		}
	}

	private void TryApplySightOverrides( ZPlayer ply )
	{
		if ( Application.IsDedicatedServer || !ply.IsValid() ) return;
		if ( !_sightMatApplied && _attSightGo.IsValid() )
		{
			if ( _attSightMrOwner != _attSightGo )
			{
				_attSightMrOwner = _attSightGo;
				_attSightMrCached = _attSightGo.GetComponent<ModelRenderer>();
			}
			var mr = _attSightMrCached;
			if ( mr.IsValid() && mr.Model is not null )
			{
				// Self-heal RT/Holo slot detection if model finished loading or reset raced with OnAttachmentModelLoaded
				if ( _sightRtSlot < 0 && _sightHoloSlot < 0 )
				{
					string oId = ply.Inventory?.ActiveOpticId ?? "";
					if ( !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out var oEx ) )
					{
						if ( oEx.IsOptic )
						{
							_sightRtSlot = FindRtLensSlot( mr, oEx.RtMat );
							if ( _sightRtSlot < 0 && string.Equals( oId, "optic13", StringComparison.OrdinalIgnoreCase ) && mr.Materials.Count > 1 )
								_sightRtSlot = 1;
							if ( _sightRtSlot >= 0 )
							{
								_ = GetOrLoadOpticTexture( oEx.ReticleMat );
								_ = GetOrLoadOpticTexture( string.IsNullOrEmpty( oEx.ScopeMat ) ? "decals/scope.png" : oEx.ScopeMat );
							}
						}
						else if ( !string.IsNullOrEmpty( oEx.HoloTex ) || !string.IsNullOrEmpty( oEx.HoloMat ) )
						{
							_sightHoloSlot = FindHoloLensSlot( mr, oEx.HoloTex );
							if ( _sightHoloSlot >= 0 ) _ = GetOrLoadOpticTexture( oEx.HoloMat );
						}
					}
				}
				if ( _sightRtSlot >= 0 && _sightRtSlot < mr.Materials.Count )
				{
					EnsureScopeResources( ply );
					if ( _scopeMat is not null )
					{
						mr.Materials.SetOverride( _sightRtSlot, _scopeMat );
						mr.Materials.Apply();
						_sightMatApplied = true;
					}
				}
				else if ( _sightHoloSlot >= 0 && _sightHoloSlot < mr.Materials.Count )
				{
					EnsureHoloMaterial( ref _holoMat, "main" );
					if ( _holoMat is not null )
					{
						mr.Materials.SetOverride( _sightHoloSlot, _holoMat );
						mr.Materials.Apply();
						_sightMatApplied = true;
					}
				}
			}
		}

		if ( !_dualMatApplied && _attDualHoloGo.IsValid() )
		{
			var mr = _attDualHoloMr.IsValid() ? _attDualHoloMr : (_attDualHoloMr = _attDualHoloGo.GetComponent<ModelRenderer>());
			if ( mr.IsValid() && mr.Model is not null )
			{
				if ( _dualHoloSlot < 0 )
				{
					_dualHoloSlot = FindHoloLensSlot( mr, "transparent_glass" );
					if ( _dualHoloSlot < 0 && mr.Materials.Count > 1 ) _dualHoloSlot = 1;
				}
				if ( _dualHoloSlot >= 0 && _dualHoloSlot < mr.Materials.Count )
				{
					EnsureHoloMaterial( ref _dualHoloMat, "dual" );
					if ( _dualHoloMat is not null )
					{
						mr.Materials.SetOverride( _dualHoloSlot, _dualHoloMat );
						mr.Materials.Apply();
						_dualMatApplied = true;
					}
				}
			}
		}
	}

	/// <summary>
	/// Auto-equips required rail mount (e.g. mount3 AK dovetail-to-picatinny, mount4 Glock rail)
	/// and secondary piggyback reflex (optic8 HAMR DeltaPoint), and hides stock ironsight bodygroups.
	/// </summary>
	private void RebuildAutoMountAndDualSight( string opticId )
	{
		DestroyExtraAttachments( resetMainSight: false );
		if ( !_wepModelGo.IsValid() || !_usingMountedModel ) return;

		var rig = _rigExact;
		// Always restore any previously hidden removehuy submaterial slots and default bodygroups first
		if ( _wepRenderer.IsValid() && _wepRenderer.Model is not null && _hiddenSubMatSlots.Count > 0 )
		{
			foreach ( int slot in _hiddenSubMatSlots )
			{
				if ( slot >= 0 && slot < _wepRenderer.Materials.Count )
					_wepRenderer.Materials.SetOverride( slot, null );
			}
			_wepRenderer.Materials.Apply();
			_hiddenSubMatSlots.Clear();
			ZGModContent.ApplyWeaponVisuals( _wepRenderer, _curAsset, applyBodyGroups: !_isSubstitutedModel );
			if ( !_isSubstitutedModel && !string.IsNullOrEmpty( rig?.FakeBodyGroups ) )
			{
				ZGModContent.ResetBodyGroups( _wepRenderer );
				ZGModContent.ApplyBodyGroups( _wepRenderer, rig.FakeBodyGroups );
			}
		}

		ZAttachmentExact oEx = null;
		bool hasOptic = !string.IsNullOrEmpty( opticId ) && ZAttachmentExactData.TryGet( opticId, out oEx ) && !string.IsNullOrEmpty( oEx.Model );
		string wid = _loadedModelWeaponId;

		// Apply stock "empty" sight submaterials when NO optic is mounted (sh_attachment.lua:187-196)
		if ( !hasOptic && !_isSubstitutedModel && _wepRenderer.IsValid() && _wepRenderer.Model is not null
			&& OpticEmptySubMaterials.TryGetValue( wid, out var emptySlots ) )
		{
			bool changed = false;
			foreach ( var kv in emptySlots )
			{
				if ( kv.Key < 0 || kv.Key >= _wepRenderer.Materials.Count ) continue;
				Material mat = string.Equals( kv.Value, "null", StringComparison.OrdinalIgnoreCase )
					? ZGModContent.GetInvisibleMaterial()
					: ZGModContent.ResolveMaterial( "mount://gmod/materials/" + kv.Value.TrimStart( '/' ) + ".vmt.vmat" );
				if ( mat is not null )
				{
					_wepRenderer.Materials.SetOverride( kv.Key, mat );
					_hiddenSubMatSlots.Add( kv.Key );
					changed = true;
				}
			}
			if ( changed ) _wepRenderer.Materials.Apply();
		}

		string mountTypeNeeded = hasOptic ? oEx.MountType : null;
		// Exact sh_attachment.lua:171 — fall back to underbarrel laser MountType if sight doesn't require a rail mount
		if ( string.IsNullOrEmpty( mountTypeNeeded ) )
		{
			string lId = Player?.Inventory?.ActiveLaserId ?? "";
			if ( !string.IsNullOrEmpty( lId ) && ZAttachmentExactData.TryGet( lId, out var lEx ) && !string.IsNullOrEmpty( lEx.MountType ) )
				mountTypeNeeded = lEx.MountType;
		}
		if ( !hasOptic && string.IsNullOrEmpty( mountTypeNeeded ) )
			return;

		// Hide stock ironsight submaterials (exact sh_attachment.lua removehuy)
		if ( hasOptic && !_isSubstitutedModel && _wepRenderer.IsValid() && _wepRenderer.Model is not null
			&& OpticRemoveSubMaterials.TryGetValue( wid, out var hideSlots ) )
		{
			var invis = ZGModContent.GetInvisibleMaterial();
			if ( invis is not null )
			{
				bool changed = false;
				foreach ( int slot in hideSlots )
				{
					if ( slot >= 0 && slot < _wepRenderer.Materials.Count )
					{
						_wepRenderer.Materials.SetOverride( slot, invis );
						_hiddenSubMatSlots.Add( slot );
						changed = true;
					}
				}
				if ( changed ) _wepRenderer.Materials.Apply();
			}
		}

		// Spawn optic-specific extra mount (scope rings / risers / front sights)
		if ( hasOptic && OpticExtraMounts.TryGetValue( opticId, out var mex ) )
		{
			string mep = ZGModContent.ResolvePath( "mount://gmod/" + mex.Model.TrimStart( '/' ) + ".vmdl" );
			if ( !string.IsNullOrEmpty( mep ) )
			{
				_activeMountExOpticId = opticId;
				_attMountExGo = SpawnExtraAttachmentGo( "Att_MountEx", opticId, mep );
			}
		}

		// Auto-equip rail mount when weapon maps mount[sightOrUnderbarrel.MountType] -> mountId (sh_attachment.lua:168-176)
		if ( !string.IsNullOrEmpty( mountTypeNeeded ) && rig?.AvailableAttachments is not null
			&& rig.AvailableAttachments.TryGetValue( "mount", out var mountSpec )
			&& mountSpec.ExplicitByKey is not null
			&& mountSpec.ExplicitByKey.TryGetValue( mountTypeNeeded, out var mountItem )
			&& !string.IsNullOrEmpty( mountItem.Id )
			&& ZAttachmentExactData.TryGet( mountItem.Id, out var mEx )
			&& !string.IsNullOrEmpty( mEx.Model ) )
		{
			string mp = ZGModContent.ResolvePath( "mount://gmod/" + mEx.Model.TrimStart( '/' ) + ".vmdl" );
			if ( !string.IsNullOrEmpty( mp ) )
			{
				_activeMountId = mountItem.Id;
				_activeMountType = mountTypeNeeded;
				_attMountGo = SpawnExtraAttachmentGo( "Att_Mount", mountItem.Id, mp );
			}
		}

		// Secondary piggyback reflex (optic8 HAMR + top DeltaPoint)
		if ( hasOptic && !string.IsNullOrEmpty( oEx.DualHoloModel ) )
		{
			string dp = ZGModContent.ResolvePath( "mount://gmod/" + oEx.DualHoloModel.TrimStart( '/' ) + ".vmdl" );
			if ( !string.IsNullOrEmpty( dp ) )
			{
				_activeDualHoloOpticId = opticId;
				_attDualHoloGo = SpawnExtraAttachmentGo( "Att_DualHolo", opticId, dp );
			}
		}
	}

	private GameObject SpawnExtraAttachmentGo( string name, string attId, string mountPath )
	{
		var go = new GameObject( true, name ) { Parent = _wepModelGo, NetworkMode = NetworkMode.Never };
		go.Tags.Add( "weapon" );
		if ( Player?.IsLocalHuman == true ) go.Tags.Add( "localweapon" );
		var mr = go.AddComponent<ModelRenderer>();
		mr.RenderType = ModelRenderer.ShadowRenderType.Off;
		if ( name == "Att_Mount" ) _attMountMr = mr;
		else if ( name == "Att_MountEx" ) _attMountExMr = mr;
		else if ( name == "Att_DualHolo" ) _attDualHoloMr = mr;
		var mdl = ZGModContent.GetModelOrFallback( mountPath, null, l =>
		{
			if ( mr.IsValid() ) { mr.Model = l; ZGModContent.FixAttachmentMaterials( mr ); OnAttachmentModelLoaded( name, attId, mr ); }
		}, out bool ok );
		if ( ok && mdl is not null ) { mr.Model = mdl; ZGModContent.FixAttachmentMaterials( mr ); OnAttachmentModelLoaded( name, attId, mr ); }
		return go;
	}

	private void PlaceExtraAttachmentsExact( ZWeaponExact rig, Vector3 muzPos, Angles muzAng )
	{
		if ( _attMountGo.IsValid() )
		{
			var mr = _attMountMr.IsValid() ? _attMountMr : (_attMountMr = _attMountGo.GetComponent<ModelRenderer>());
			_attMountGo.Enabled = !string.IsNullOrEmpty( _activeMountId ) && mr.IsValid() && mr.Model is not null;
			if ( _attMountGo.Enabled && rig?.AvailableAttachments is not null
				&& rig.AvailableAttachments.TryGetValue( "mount", out var mountSpec )
				&& mountSpec.ExplicitByKey is not null
				&& mountSpec.ExplicitByKey.TryGetValue( _activeMountType, out var item ) )
			{
				ZAttachmentExactData.TryGet( _activeMountId, out var mEx );
				var vec = item.Offset + (mEx?.Offset ?? Vector3.Zero);
				var ang = item.Angle + (mEx?.Angle ?? Angles.Zero);
				var (wp, wa) = ZMath.LocalToWorld( vec, ang, muzPos, muzAng );
				_attMountGo.WorldPosition = wp;
				_attMountGo.WorldRotation = wa.ToRotation();
				_attMountGo.WorldScale = mEx?.ModelScale > 0.05f ? mEx.ModelScale : 1f;
			}
		}

		if ( _attMountExGo.IsValid() )
		{
			var mr = _attMountExMr.IsValid() ? _attMountExMr : (_attMountExMr = _attMountExGo.GetComponent<ModelRenderer>());
			bool ok = _attSightGo.IsValid() && _attSightGo.Enabled && !string.IsNullOrEmpty( _activeMountExOpticId ) && mr.IsValid() && mr.Model is not null;
			_attMountExGo.Enabled = ok;
			if ( ok && OpticExtraMounts.TryGetValue( _activeMountExOpticId, out var mex ) )
			{
				var (wp, wa) = ZMath.LocalToWorld( mex.Pos, mex.Ang, _attSightGo.WorldPosition, _attSightGo.WorldRotation.Angles() );
				_attMountExGo.WorldPosition = wp;
				_attMountExGo.WorldRotation = wa.ToRotation();
				_attMountExGo.WorldScale = 1f;
			}
		}

		if ( _attDualHoloGo.IsValid() )
		{
			var mr = _attDualHoloMr.IsValid() ? _attDualHoloMr : (_attDualHoloMr = _attDualHoloGo.GetComponent<ModelRenderer>());
			bool ok = _attSightGo.IsValid() && _attSightGo.Enabled && !string.IsNullOrEmpty( _activeDualHoloOpticId ) && mr.IsValid() && mr.Model is not null;
			_attDualHoloGo.Enabled = ok;
			if ( ok && ZAttachmentExactData.TryGet( _activeDualHoloOpticId, out var oEx ) )
			{
				var (wp, wa) = ZMath.LocalToWorld( oEx.DualHoloOffset, oEx.DualHoloAngle, _attSightGo.WorldPosition, _attSightGo.WorldRotation.Angles() );
				_attDualHoloGo.WorldPosition = wp;
				_attDualHoloGo.WorldRotation = wa.ToRotation();
				_attDualHoloGo.WorldScale = 1.2f;
			}
		}
	}

	private void UpdateSuppressorHeat( ZPlayer ply, float dt )
	{
		var inv = ply.Inventory;
		string wepId = inv?.ActiveWeaponId ?? "";
		string barrelId = inv?.ActiveBarrelId ?? "";
		if ( !string.Equals( wepId, _lastHeatWeaponId, StringComparison.Ordinal )
			|| !string.Equals( barrelId, _lastHeatBarrelId, StringComparison.Ordinal ) )
		{
			_lastHeatWeaponId = wepId;
			_lastHeatBarrelId = barrelId;
			_suppressorHeat = 0f;
			_prevSuppressorHeat = 0f;
			_lastHeatIsSuppressor = !string.IsNullOrEmpty( barrelId ) && (
				barrelId.Contains( "supressor", StringComparison.OrdinalIgnoreCase )
				|| barrelId.Contains( "suppressor", StringComparison.OrdinalIgnoreCase )
				|| barrelId.Contains( "silencer", StringComparison.OrdinalIgnoreCase ));
			_barrelTintDirty = true;
		}
		bool isSuppressor = _lastHeatIsSuppressor;
		if ( !isSuppressor )
		{
			_suppressorHeat = 0f;
			_prevSuppressorHeat = 0f;
			if ( !_barrelTintDirty ) return;
		}
		else
		{
			// Track heat rises on both Host and remote clients (BroadcastShotFxRpc) for accurate 1.0s cooldown
			if ( _suppressorHeat > _prevSuppressorHeat + 0.001f )
				_lastHeatRiseTime = Time.Now;
			float lastShot = MathF.Max( MathF.Max( _lastShotTime, _lastShootRealTime ), _lastHeatRiseTime );
			// Exact sh_worldmodel.lua:818-821: wait 1.0s after last shot, then decay via LerpFT(0.001, heat, 0)
			if ( _suppressorHeat > 0f && Time.Now > lastShot + 1f )
			{
				_suppressorHeat = ZMath.LerpFT( 0.001f, _suppressorHeat, 0f, dt );
				if ( _suppressorHeat < 0.01f ) _suppressorHeat = 0f;
			}
			_prevSuppressorHeat = _suppressorHeat;
			if ( _suppressorHeat <= 0.1f && !_barrelTintDirty ) return;
		}
		if ( !_attBarrelGo.IsValid() || !_attBarrelGo.Enabled ) return;
		if ( _attBarrelMrOwner != _attBarrelGo )
		{
			_attBarrelMrOwner = _attBarrelGo;
			_attBarrelMrCached = _attBarrelGo.GetComponent<ModelRenderer>();
		}
		var mr = _attBarrelMrCached;
		if ( !mr.IsValid() ) return;
		// Exact sh_attachment.lua:297-298 SetColorModulation(1 + 5 * dmgStack2 / 30, 1, 1) — suppressor barrels only
		if ( isSuppressor && _suppressorHeat > 0.1f )
		{
			float glow = 1f + 5f * Math.Clamp( _suppressorHeat / 30f, 0f, 2f );
			mr.Tint = new Color( glow, 1f, 1f );
			_barrelTintDirty = true;
		}
		else
		{
			mr.Tint = Color.White;
			_barrelTintDirty = false;
		}
	}

	/// <summary>
	/// Called in ZPlayer.OnPreRender right AFTER UpdateLocalCamera() so eye position/angles match the main camera
	/// with zero 1-frame parallax lag. Updates PiP RT camera, 3-layer eye-box vignette, and holo collimation uniforms.
	/// </summary>
	public void UpdateOptics( ZPlayer ply )
	{
		if ( Application.IsDedicatedServer || !ply.IsValid() ) return;

		// Keep optic FOV bounds synced on every weapon/optic switch (zero string allocation per frame!)
		var inv = ply.Inventory;
		string wId = inv?.ActiveWeaponId ?? "";
		string oId = inv?.ActiveOpticId ?? "";
		if ( !string.Equals( wId, _lastBoundsWeaponId, StringComparison.Ordinal )
			|| !string.Equals( oId, _lastBoundsOpticId, StringComparison.Ordinal ) )
		{
			_lastBoundsWeaponId = wId;
			_lastBoundsOpticId = oId;
			RefreshOpticFovBounds();
		}

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		UpdateSuppressorHeat( ply, dt );

		// Smooth backup-sight vertical lift (sh_weaponatts.lua:635 — 12 up, 4 down)
		ZAttachmentExact oEx = null;
		bool hasAtt = !string.IsNullOrEmpty( oId ) && ZAttachmentExactData.TryGet( oId, out oEx ) && !string.IsNullOrEmpty( oEx.Model );
		float targetUp = (hasAtt && UsingBackupSight && oEx.DualSightUpOffset > 0.01f) ? oEx.DualSightUpOffset : 0f;
		_dualUpViewLerp = MathX.Lerp( _dualUpViewLerp, targetUp, Math.Clamp( dt * (targetUp > _dualUpViewLerp ? 12f : 4f), 0f, 1f ) );
		_displayOpticFov = MathX.Lerp( _displayOpticFov, CurrentOpticFov, Math.Clamp( dt * 14f, 0f, 1f ) );

		// Retry applying compiled optic shader material if it finished compiling asynchronously
		if ( (!_sightMatApplied && _attSightGo.IsValid()) || (!_dualMatApplied && _attDualHoloGo.IsValid()) )
			TryApplySightOverrides( ply );

		var def = inv?.ActiveDef;
		var org = ply.Organism;
		bool alive = (org?.Alive ?? false) && !(org?.Otrub ?? false);
		bool gunVisible = alive && _wepModelGo.IsValid() && _wepModelGo.Enabled && def is { IsFirearm: true };
		bool isLocal = ply.IsLocalHuman;
		var cam = Scene.Camera;
		if ( isLocal && _wepModelGo.IsValid() && !_wepModelGo.Tags.Has( "localweapon" ) )
			_wepModelGo.Tags.Add( "localweapon" );

		// Sync underbarrel attachment flashlight exact FarZ / cone / NVG gating & GPU shadow safety (sh_attachment.lua:478-534)
		SyncAttachmentFlashlight( ply, gunVisible );

		// Fast-path skip when not holding a firearm with any optic/holo/osipr (saves GetMuzzleTrace per bot/frame!)
		bool maybeOsipr = gunVisible && !hasAtt && string.Equals( def?.Id, "weapon_osipr", StringComparison.OrdinalIgnoreCase );
		bool maybeBuiltin = !hasAtt && gunVisible && def is not null && BuiltinScopeSpecs.ContainsKey( def.Id );
		if ( !gunVisible || (!hasAtt && !maybeOsipr && !maybeBuiltin) )
		{
			if ( _builtinRtSlot >= 0 )
			{
				_builtinRtWeaponId = "";
				_builtinRtModel = null;
				_builtinRtSlot = -1;
				_builtinMatApplied = false;
			}
			if ( _internalHoloGo.IsValid() && _internalHoloGo.Enabled ) _internalHoloGo.Enabled = false;
			if ( _scopeCam.IsValid() && _scopeCam.Enabled ) _scopeCam.Enabled = false;
			HasLivePiPScope = false;
			HasLiveHoloLens = false;
			return;
		}

		// Check built-in optic (combinesniper / crossbow) when no attachment optic is equipped
		bool builtinOptic = false;
		BuiltinScopeSpec builtinSpec = default;
		if ( !hasAtt && gunVisible && def is not null && BuiltinScopeSpecs.TryGetValue( def.Id, out builtinSpec ) && _wepRenderer.IsValid() && _wepRenderer.Model is not null )
		{
			if ( _builtinRtWeaponId != def.Id || _builtinRtModel != _wepRenderer.Model )
			{
				_builtinRtWeaponId = def.Id;
				_builtinRtModel = _wepRenderer.Model;
				_builtinMatApplied = false;
				_builtinRtSlot = FindRtLensSlot( _wepRenderer, builtinSpec.PreferredMat );
				if ( _builtinRtSlot < 0 && _usingMountedModel && builtinSpec.FallbackSlot >= 0 && builtinSpec.FallbackSlot < _wepRenderer.Materials.Count )
					_builtinRtSlot = builtinSpec.FallbackSlot;
				if ( _builtinRtSlot >= 0 )
				{
					_ = GetOrLoadOpticTexture( builtinSpec.ReticleMat );
					_ = GetOrLoadOpticTexture( builtinSpec.ScopeMat );
				}
			}
			if ( _builtinRtSlot >= 0 && !_builtinMatApplied )
			{
				EnsureScopeResources( ply );
				if ( _scopeMat is not null && _builtinRtSlot < _wepRenderer.Materials.Count )
				{
					_wepRenderer.Materials.SetOverride( _builtinRtSlot, _scopeMat );
					_wepRenderer.Materials.Apply();
					_builtinMatApplied = true;
				}
			}
			builtinOptic = _builtinRtSlot >= 0 && _builtinMatApplied && _scopeMat is not null;
		}
		else
		{
			_builtinRtWeaponId = "";
			_builtinRtModel = null;
			_builtinRtSlot = -1;
			_builtinMatApplied = false;
		}

		bool isPipOptic = gunVisible && ((hasAtt && oEx.IsOptic && _sightRtSlot >= 0 && _sightMatApplied && _attSightGo.IsValid() && _attSightGo.Enabled) || builtinOptic);
		bool isHolo = gunVisible && hasAtt && !oEx.IsOptic && _sightHoloSlot >= 0 && _sightMatApplied && _attSightGo.IsValid() && _attSightGo.Enabled;
		bool hasDualHolo = gunVisible && hasAtt && _dualHoloSlot >= 0 && _dualMatApplied && _attDualHoloGo.IsValid() && _attDualHoloGo.Enabled;

		// Recover RT/camera if attachment loaded before local ownership resolved
		if ( isLocal && isPipOptic && (_scopeRt is null || !_scopeCam.IsValid()) )
			EnsureScopeResources( ply );

		HasLivePiPScope = isPipOptic && isLocal && _scopeRt is not null && _scopeCam.IsValid();

		// 1. Holographic / Red-Dot infinite-plane collimation (1P + nearby 3P) + OSIPR built-in internalholo
		bool nearCam = isLocal || !cam.IsValid() || cam.WorldPosition.DistanceSquared( _baseGunPos ) < 260f * 260f;
		GetMuzzleTrace( ply, out var muzPos, out var traceAng );
		var boreRot = traceAng.ToRotation();
		bool hasInternalHolo = UpdateInternalHolo( ply, def, gunVisible && !hasAtt, nearCam, cam, boreRot );
		HasLiveHoloLens = isHolo || (hasDualHolo && UsingBackupSight) || hasInternalHolo;

		if ( isHolo && _holoMat is not null )
		{
			bool isOkp = oEx.Id.StartsWith( "holo5", StringComparison.OrdinalIgnoreCase ) || oEx.Id.StartsWith( "holo6", StringComparison.OrdinalIgnoreCase );
			bool dotOnly = oEx.Id is "holo16" or "holo8" or "holo11" or "holo15" or "holo17";
			PushHoloUniforms( _holoMat, boreRot, oEx.HoloMat, oEx.HoloColor, oEx.HoloSize, oEx.HoloLum, dotOnly, active: nearCam, fallbackGreen: isOkp );
		}
		if ( hasDualHolo && _dualHoloMat is not null )
			PushHoloUniforms( _dualHoloMat, boreRot, oEx.HoloMat, oEx.HoloColor, oEx.HoloSize > 0.05f ? oEx.HoloSize : 0.38f, 1.0f, dotOnly: true, active: nearCam, fallbackGreen: false );

		// 2. PiP RT Scope (cl_optics.lua:101-270)
		if ( !isPipOptic || _scopeMat is null )
		{
			if ( _scopeCam.IsValid() ) _scopeCam.Enabled = false;
			return;
		}

		bool inThirdOrGoPro = ZConVars.ThirdPerson || (ZConVars.GoProMode && ZConVars.AllowGoPro);
		bool wantRender = isLocal && !inThirdOrGoPro && cam.IsValid() && _scopeCam.IsValid() && _scopeRt is not null
			&& (_adsBlend > 0.12f || DebugForceAds)
			&& !UsingBackupSight;

		if ( !wantRender )
		{
			_scopeMat.Set( "ScopeParams", new Vector4( 1f, 0f, 0f, 0f ) );
			if ( _scopeCam.IsValid() ) _scopeCam.Enabled = false;
			return;
		}

		// Exact DoRT geometry (cl_optics.lua:105-244)
		bool scopeDef = builtinOptic;
		Vector3 localScopePos = scopeDef ? builtinSpec.LocalScopePos : oEx.LocalScopePos;
		float scopeBlackout = scopeDef ? MathF.Max( builtinSpec.ScopeBlackout, 200f ) : MathF.Max( oEx.ScopeBlackout, 200f );
		float blackoutSize = scopeDef ? MathF.Max( builtinSpec.BlackoutSize, 1200f ) : MathF.Max( oEx.BlackoutSize, 1200f );
		float reticleSize = scopeDef ? MathF.Max( builtinSpec.ReticleSize, 500f ) : MathF.Max( oEx.ReticleSize, 500f );
		float reticleRotDeg = scopeDef ? builtinSpec.ReticleRot : oEx.ReticleRot;
		bool sfp = scopeDef ? builtinSpec.Sfp : oEx.ReticleScaleWithFov; // perekrestieSize=true -> SFP constant size
		float zoomFov = MathF.Max( _displayOpticFov, 0.5f );

		Vector3 basePos = (!scopeDef && _attSightGo.IsValid()) ? _attSightGo.WorldPosition : muzPos;
		Vector3 scopePos = basePos + boreRot * localScopePos;
		Vector3 viewOrigin = cam.WorldPosition;
		Rotation viewRot = cam.WorldRotation;

		var (_, point, _) = ZMath.DistanceToLine( viewOrigin, viewOrigin + boreRot.Forward * 50f, scopePos );
		var (scopeOff, _) = ZMath.WorldToLocal( point, Angles.Zero, scopePos, viewRot.Angles() );

		// Parallax tilt: mul = 4 * ZoomFOV / 7 * (scopedef ? 400/scope_blackout : 1)
		float mul = 4f * zoomFov / 7f * (scopeDef ? (400f / scopeBlackout) : 1f);
		// Source right is -y; scopeOff.y is left, scopeOff.z is up
		var rtAng = traceAng + new Angles( scopeOff.z * mul, -scopeOff.y * mul, 0f );
		var rtRot = rtAng.ToRotation();

		// Origin clip guard (eye -> scopePos + dir*5)
		var toScope = scopePos - viewOrigin;
		var norm = toScope.LengthSquared > 0.0001f ? toScope.Normal : rtRot.Forward;
		var clipTr = Scene.Trace.Ray( viewOrigin, scopePos + norm * 5f )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "localweapon", "localplayerbody", "effect", "trigger", "pickup" ).Run();
		Vector3 rtOrigin = clipTr.Hit ? clipTr.HitPosition - norm * 5f : scopePos;

		float dist = MathF.Max( scopePos.Distance( viewOrigin ), 1f );
		// Exact Source 1 square RT vertical FOV conversion without 5° clamp (cl_optics.lua:167 — allows 20x optic6 zoom!)
		float rawGmodRtFov = Math.Clamp( zoomFov / dist * 12f, 0.5f, 60f );
		float rtHalfRad = rawGmodRtFov * (MathF.PI / 360f);
		float rtFov = Math.Clamp( 2f * MathF.Atan( MathF.Tan( rtHalfRad ) * 0.75f ) * (180f / MathF.PI), 0.38f, 45f );

		// Project scopePos & point into main camera view (with real screen aspect) to compute exact diffa (cl_optics.lua:175-189)
		float screenAspect = Screen.Aspect > 0.1f ? Screen.Aspect : (16f / 9f);
		float mainVFov = Math.Clamp( cam.FieldOfView, 25f, 120f );
		Vector2 ndc1 = ProjectToNdc( viewOrigin, viewRot, mainVFov, scopePos, screenAspect );
		Vector2 ndc2 = ProjectToNdc( viewOrigin, viewRot, mainVFov, point, screenAspect );
		Vector2 diffa = (ndc1 - ndc2) * 512f;
		float cullLimitSq = 10000f / MathF.Max( scopeBlackout / 400f, 0.25f );

		// Project aimWay (infinite bore point) into square 1:1 RT camera UV
		Vector3 aimWay = rtOrigin + boreRot.Forward * 100000f;
		Vector2 aimNdc = ProjectToNdc( rtOrigin, rtRot, rtFov, aimWay, 1f );
		Vector2 retOffsetUv = aimNdc * 0.5f;

		float distMul = MathF.Min( 15f, 3f * (15f / zoomFov) );
		float retShiftPx = (retOffsetUv * ScopeVirtualSize * distMul).Length;
		bool blackout = diffa.LengthSquared > cullLimitSq || retShiftPx > 2048f || (_adsBlend < 0.12f && !DebugForceAds);

		if ( blackout )
		{
			_scopeMat.Set( "ScopeParams", new Vector4( 1f, 0f, 1f, 1f ) );
			_scopeCam.Enabled = false;
			return;
		}

		_scopeCamGo.WorldPosition = rtOrigin;
		_scopeCamGo.WorldRotation = rtRot;
		_scopeCam.FieldOfView = rtFov;
		_scopeCam.Enabled = true;

		// SFP vs FFP reticle scale (cl_optics.lua:240)
		float retScaleUv = (reticleSize / 512f) / (sfp ? 4f : (zoomFov / 3f));
		retScaleUv = Math.Clamp( retScaleUv, 0.12f, 6.5f );

		var retTex = scopeDef ? GetOrLoadOpticTexture( builtinSpec.ReticleMat ) : GetOrLoadOpticTexture( oEx.ReticleMat );
		var vigTex = scopeDef ? GetOrLoadOpticTexture( builtinSpec.ScopeMat ) : GetOrLoadOpticTexture( string.IsNullOrEmpty( oEx.ScopeMat ) ? "decals/scope.png" : oEx.ScopeMat );

		// Exact cl_optics.lua:237-250 eye-box vignette scale & parallax offsets.
		// decals/scope.png has a 0.1465-diameter transparent center hole, whereas shader fallback circle has 0.80 diameter (ratio 0.183).
		float blk = blackoutSize * 0.75f;
		float rawBlackScale = (blk * 0.75f + 512f) / 512f;
		float rawGrayScale = (blk * 2.0f + 512f) / 512f;
		float blackScale = vigTex is not null ? rawBlackScale : (rawBlackScale * 0.183f);
		float grayScale = vigTex is not null ? rawGrayScale : (rawGrayScale * 0.183f);
		Vector2 off1 = vigTex is not null ? (-retOffsetUv * distMul) : (-retOffsetUv * (distMul * 0.35f));
		Vector2 off2 = vigTex is not null ? (-diffa * (distMul / 256f)) : (-diffa * (distMul * 0.0008f));

		_scopeMat.Set( "ScopeRT", _scopeRt );
		if ( retTex is not null ) _scopeMat.Set( "ReticleTex", retTex );
		if ( vigTex is not null ) _scopeMat.Set( "ScopeVignette", vigTex );
		_scopeMat.Set( "ScopeParams", new Vector4( retScaleUv, reticleRotDeg.DegreeToRadian(), 1f, 0f ) );
		_scopeMat.Set( "EyeRelief", new Vector4( off1.x, off1.y, off2.x, off2.y ) );
		_scopeMat.Set( "ReticleOffset", new Vector4( retOffsetUv.x, retOffsetUv.y, retTex is not null ? 1f : 0f, vigTex is not null ? 1f : 0f ) );
		_scopeMat.Set( "ScopeExtra", new Vector4( ScopeRtApplySrgbToLinear ? 1f : 0f, blackScale, grayScale, 1f ) );
	}

	/// <summary>Exact weapon_osipr.lua:44-48 &amp; cl_optics.lua:421-427 built-in cyan internalholo aperture.</summary>
	private bool UpdateInternalHolo( ZPlayer ply, ZWeaponDef def, bool eligible, bool nearCam, CameraComponent cam, Rotation boreRot )
	{
		bool isOsipr = eligible && string.Equals( def?.Id, "weapon_osipr", StringComparison.OrdinalIgnoreCase );
		if ( !isOsipr || !_wepModelGo.IsValid() )
		{
			if ( _internalHoloGo.IsValid() ) _internalHoloGo.Enabled = false;
			return false;
		}
		EnsureHoloMaterial( ref _internalHoloMat, "internal" );
		if ( _internalHoloMat is null ) return false;

		if ( !_internalHoloGo.IsValid() )
		{
			var planeMdl = Model.Load( ZModels.Plane );
			if ( planeMdl is null ) return false;
			_internalHoloGo = new GameObject( true, "ZInternalHolo" ) { Parent = _wepModelGo, NetworkMode = NetworkMode.Never };
			_internalHoloGo.Tags.Add( "weapon" );
			if ( ply.IsLocalHuman ) _internalHoloGo.Tags.Add( "localweapon" );
			_internalHoloMr = _internalHoloGo.AddComponent<ModelRenderer>();
			_internalHoloMr.Model = planeMdl;
			_internalHoloMr.RenderType = ModelRenderer.ShadowRenderType.Off;
			_internalHoloMr.MaterialOverride = _internalHoloMat;
		}

		Vector3 refEye = cam.IsValid() ? cam.WorldPosition : ply.GetEyeTransform().Position;
		if ( !GetZoomPos( ply, refEye, out var zPos, out var zAng ) )
		{
			_internalHoloGo.Enabled = false;
			return false;
		}
		var (sightPos, _) = ZMath.LocalToWorld( new Vector3( 15f, 0f, 0f ), Angles.Zero, zPos, zAng );
		var sz = _internalHoloMr.Model?.Bounds.Size ?? new Vector3( 100f, 100f, 1f );
		float maxDim = MathF.Max( MathF.Max( sz.x, sz.y ), 1f );
		_internalHoloGo.WorldPosition = sightPos;
		_internalHoloGo.WorldRotation = boreRot * Rotation.FromPitch( 90f );
		_internalHoloGo.WorldScale = 1.6f / maxDim; // 0.8 HU radius = 1.6 HU diameter
		_internalHoloGo.Enabled = nearCam;

		PushHoloUniforms( _internalHoloMat, boreRot, "effects/sun_textures/birthshock", new Color( 79f / 255f, 1f, 1f, 1f ), 0.5f, 1.0f, dotOnly: true, active: nearCam, fallbackGreen: false, glassOpacity: 0f );
		return true;
	}

	private void SyncAttachmentFlashlight( ZPlayer ply, bool gunVisible )
	{
		// Keep legacy component on _attLaserGo off so our offset child SpotLight is the single emitter
		if ( _attFlashlight.IsValid() ) _attFlashlight.Enabled = false;

		var inv = ply.Inventory;
		string lId = inv?.ActiveLaserId ?? "";
		// Exact sh_attachment.lua:478: weapon flashlight uses ActiveLaserToggle bit 1 (& 2) and stays ON during reload!
		bool active = gunVisible && (((inv?.ActiveLaserToggle ?? 0) & 2) != 0) && !string.IsNullOrEmpty( lId );
		if ( !active || !ZAttachmentExactData.TryGet( lId, out var lEx ) || !lEx.SupportFlashlight )
		{
			if ( _opticFlashlight.IsValid() ) _opticFlashlight.Enabled = false;
			return;
		}
		bool localNvg = ZPlayer.Local?.Armor?.NvgActive == true;
		if ( lEx.NvgFlashlight && !localNvg )
		{
			if ( _opticFlashlight.IsValid() ) _opticFlashlight.Enabled = false;
			return;
		}

		if ( !_attFlashlightGo.IsValid() && _wepModelGo.IsValid() )
		{
			_attFlashlightGo = new GameObject( true, "ZAttFlashlight" ) { Parent = _wepModelGo, NetworkMode = NetworkMode.Never };
			_opticFlashlight = _attFlashlightGo.AddComponent<SpotLight>();
			_opticFlashlight.Shadows = false;
		}
		if ( !_opticFlashlight.IsValid() ) return;

		// Exact sh_attachment.lua:455, 511-512: LocalToWorld(offsetPos, offsetAng) + Forward * 10
		if ( _attLaserGo.IsValid() && _attLaserGo.Enabled )
		{
			var (lp, la) = ZMath.LocalToWorld( lEx.OffsetPos, lEx.OffsetAng, _attLaserGo.WorldPosition, _attLaserGo.WorldRotation.Angles() );
			var lr = la.ToRotation();
			_attFlashlightGo.WorldPosition = lp + lr.Forward * 10f;
			_attFlashlightGo.WorldRotation = lr;
		}
		else
		{
			GetMuzzleTrace( ply, out var mPos, out var mAng );
			var mr = mAng.ToRotation();
			_attFlashlightGo.WorldPosition = mPos + mr.Forward * 10f;
			_attFlashlightGo.WorldRotation = mr;
		}

		// Exact sh_weaponatts.lua FarZ / LightSize (clamped safely for GTX 1660 SUPER, Shadows strictly false)
		float coneOuter = Math.Clamp( lEx.LightSize > 5f ? lEx.LightSize : 50f, 24f, 80f );
		_opticFlashlight.Radius = Math.Clamp( lEx.FarZ > 100f ? lEx.FarZ : 1600f, 300f, 3000f );
		_opticFlashlight.ConeOuter = coneOuter;
		_opticFlashlight.ConeInner = coneOuter * 0.45f;
		_opticFlashlight.Shadows = false;
		_opticFlashlight.LightColor = lEx.NvgFlashlight
			? new Color( 0.45f, 1f, 0.55f ) * 2.8f
			: new Color( 1f, 0.96f, 0.88f ) * 2.2f;
		_opticFlashlight.Enabled = true;
	}

	private static void PushHoloUniforms( Material mat, Rotation boreRot, string holoMatPath, Color color, float holoSize, float holoLum, bool dotOnly, bool active, bool fallbackGreen, float glassOpacity = 0.065f )
	{
		var tex = GetOrLoadOpticTexture( holoMatPath );
		if ( tex is not null ) mat.Set( "HoloTex", tex );
		float angSize = MathF.Max( holoSize, 0.05f ) * 0.105f;
		Color col;
		if ( tex is not null )
			col = color.a > 0.05f ? color : Color.White;
		else if ( color.a > 0.05f && (color.r < 0.98f || color.g < 0.98f || color.b < 0.98f) )
			col = color;
		else
			col = fallbackGreen ? new Color( 0.10f, 1f, 0.55f, 1f ) : new Color( 1f, 0.14f, 0.08f, 1f );
		mat.Set( "HoloColor", new Vector4( col.r, col.g, col.b, 1f ) );
		mat.Set( "SightForward", new Vector4( boreRot.Forward.x, boreRot.Forward.y, boreRot.Forward.z, angSize ) );
		mat.Set( "SightRight", new Vector4( boreRot.Right.x, boreRot.Right.y, boreRot.Right.z, holoLum ) );
		mat.Set( "SightUp", new Vector4( boreRot.Up.x, boreRot.Up.y, boreRot.Up.z, active ? 1f : 0f ) );
		mat.Set( "HoloFlags", new Vector4( tex is not null ? 1f : 0f, glassOpacity, dotOnly ? 1f : 0f, 0f ) );
	}

	private static Vector2 ProjectToNdc( Vector3 camPos, Rotation camRot, float vFovDeg, Vector3 worldPt, float aspect )
	{
		Vector3 d = worldPt - camPos;
		float z = Vector3.Dot( d, camRot.Forward );
		if ( z <= 0.001f ) return new Vector2( 10f, 10f );
		float x = Vector3.Dot( d, camRot.Right );
		float y = -Vector3.Dot( d, camRot.Up );
		float halfTanY = MathF.Tan( vFovDeg.DegreeToRadian() * 0.5f );
		if ( halfTanY <= 0.0001f ) return Vector2.Zero;
		float halfTanX = halfTanY * MathF.Max( aspect, 0.1f );
		return new Vector2( x / (z * halfTanX), y / (z * halfTanY) );
	}
}

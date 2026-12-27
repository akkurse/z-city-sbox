using System.IO;
using System.Text;

namespace ZCity;

/// <summary>
/// Runtime binary Source 1 MDL animation bank (.zanim, baked from Z-City's authentic GMA .mdl files
/// because s&box 26.12's SourceEngine mount currently reports AnimationCount = 0 for Source 1 models).
/// Stores bone hierarchy, bind pose, and per-sequence quantized local pos/quat tracks sampled at up to 30 Hz.
/// </summary>
public sealed class ZAnimBank
{
	public readonly struct BoneDef
	{
		public readonly string Name;
		public readonly int Parent;
		public readonly Vector3 BindPos;
		public readonly Rotation BindRot;
		public BoneDef( string name, int parent, Vector3 pos, Rotation rot )
		{
			Name = name; Parent = parent; BindPos = pos; BindRot = rot;
		}
	}

	public sealed class Track
	{
		public int BoneIdx;
		public bool IsConst;
		public Vector3[] Pos;
		public Rotation[] Rot;
	}

	public sealed class Sequence
	{
		public string Name;
		public float Duration;
		public bool Looping;
		public bool IsDelta;
		public bool IsPostDelta;
		public int FrameCount;
		public Track[] Tracks;
	}

	public string Key { get; }
	public BoneDef[] Bones { get; }
	public Dictionary<string, int> BoneByName { get; }
	public Dictionary<string, Sequence> SeqByName { get; }
	public Sequence[] Sequences { get; }
	private Dictionary<string, Sequence[]> _grid3x3Cache;

	private ZAnimBank( string key, BoneDef[] bones, Sequence[] seqs )
	{
		Key = key;
		Bones = bones;
		Sequences = seqs;
		BoneByName = new Dictionary<string, int>( bones.Length * 2, StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < bones.Length; i++ )
		{
			string nm = bones[i].Name;
			BoneByName[nm] = i;
			string san = ZBoneUtil.Sanitize( nm );
			if ( !ReferenceEquals( san, nm ) ) BoneByName.TryAdd( san, i );
		}
		SeqByName = new Dictionary<string, Sequence>( seqs.Length, StringComparer.OrdinalIgnoreCase );
		foreach ( var s in seqs ) SeqByName[s.Name] = s;
		EnsureGrid3x3Cache();
	}

	private Dictionary<string, Sequence[]> EnsureGrid3x3Cache()
	{
		if ( _grid3x3Cache is not null ) return _grid3x3Cache;
		var cache = new Dictionary<string, Sequence[]>( StringComparer.OrdinalIgnoreCase );
		if ( Sequences is not null )
		{
			foreach ( var s in Sequences )
			{
				if ( s is null || string.IsNullOrEmpty( s.Name ) ) continue;
				int split = s.Name.LastIndexOf( "__", StringComparison.Ordinal );
				if ( split <= 0 || split + 2 >= s.Name.Length ) continue;
				if ( int.TryParse( s.Name.AsSpan( split + 2 ), out int cell ) && cell >= 0 && cell < 9 )
				{
					string baseName = s.Name[..split];
					if ( !cache.TryGetValue( baseName, out var grid ) )
					{
						grid = new Sequence[9];
						cache[baseName] = grid;
					}
					grid[cell] = s;
				}
			}
		}
		_grid3x3Cache = cache;
		return cache;
	}

	private static readonly Dictionary<string, ZAnimBank> Cache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> Missing = new( StringComparer.OrdinalIgnoreCase );

	public static string ModelPathToKey( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return "";
		var s = path.Replace( '\\', '/' ).ToLowerInvariant();
		int mi = s.IndexOf( "models/", StringComparison.Ordinal );
		if ( mi >= 0 ) s = s[mi..];
		if ( s.EndsWith( ".vmdl_c", StringComparison.Ordinal ) ) s = s[..^7];
		if ( s.EndsWith( ".vmdl", StringComparison.Ordinal ) ) s = s[..^5];
		if ( s.EndsWith( ".mdl", StringComparison.Ordinal ) ) s = s[..^4];
		var sb = new StringBuilder( s.Length );
		bool prevUs = false;
		foreach ( char c in s )
		{
			if ( (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' )
			{
				sb.Append( c );
				prevUs = false;
			}
			else if ( !prevUs && sb.Length > 0 )
			{
				sb.Append( '_' );
				prevUs = true;
			}
		}
		return sb.ToString().TrimEnd( '_' );
	}

	public static ZAnimBank GetForModel( string modelPathOrRes )
	{
		string key = ModelPathToKey( modelPathOrRes );
		if ( string.IsNullOrEmpty( key ) ) return null;
		if ( Cache.TryGetValue( key, out var cached ) ) return cached;
		if ( Missing.Contains( key ) ) return null;

		string rel = $"zanim/{key}.zanim";
		if ( !FileSystem.Mounted.FileExists( rel ) )
		{
			Missing.Add( key );
			return null;
		}
		try
		{
			var bytes = FileSystem.Mounted.ReadAllBytes( rel );
			var bank = Parse( key, bytes.ToArray() );
			if ( bank is not null ) { Cache[key] = bank; return bank; }
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[ZAnim] Failed to load {rel}: {ex.Message}" );
		}
		Missing.Add( key );
		return null;
	}

	private static ZAnimBank Parse( string key, byte[] data )
	{
		if ( data is null || data.Length < 8 ) return null;
		using var ms = new MemoryStream( data );
		using var br = new BinaryReader( ms, Encoding.UTF8 );
		if ( br.ReadByte() != 'Z' || br.ReadByte() != 'A' || br.ReadByte() != 'N' || br.ReadByte() != 'M' ) return null;
		byte ver = br.ReadByte();
		if ( ver != 1 ) return null;

		int nb = br.ReadUInt16();
		var bones = new BoneDef[nb];
		for ( int i = 0; i < nb; i++ )
		{
			int nl = br.ReadByte();
			string name = Encoding.UTF8.GetString( br.ReadBytes( nl ) );
			int parent = br.ReadInt16();
			float bpx = br.ReadSingle(), bpy = br.ReadSingle(), bpz = br.ReadSingle();
			var pos = (float.IsFinite( bpx ) && float.IsFinite( bpy ) && float.IsFinite( bpz ))
				? new Vector3( bpx, bpy, bpz ) : Vector3.Zero;
			float bqx = br.ReadSingle(), bqy = br.ReadSingle(), bqz = br.ReadSingle(), bqw = br.ReadSingle();
			float bqLenSq = bqx * bqx + bqy * bqy + bqz * bqz + bqw * bqw;
			var rot = (float.IsFinite( bqLenSq ) && bqLenSq > 1e-8f)
				? new Rotation( bqx, bqy, bqz, bqw ).Normal : Rotation.Identity;
			bones[i] = new BoneDef( name, parent, pos, rot );
		}

		int ns = br.ReadUInt16();
		var seqs = new Sequence[ns];
		const float InvQ = 1f / 32767f;
		for ( int i = 0; i < ns; i++ )
		{
			int nl = br.ReadByte();
			string sname = Encoding.UTF8.GetString( br.ReadBytes( nl ) );
			float dur = br.ReadSingle();
			byte flags = br.ReadByte();
			int fc = br.ReadUInt16();
			int tc = br.ReadUInt16();
			var tracks = new Track[tc];
			for ( int t = 0; t < tc; t++ )
			{
				int bidx = br.ReadUInt16();
				byte mode = br.ReadByte();
				bool isConst = mode == 1;
				int cnt = isConst ? 1 : fc;
				var ps = new Vector3[cnt];
				var qs = new Rotation[cnt];
				for ( int f = 0; f < cnt; f++ )
				{
					float px = br.ReadSingle(), py = br.ReadSingle(), pz = br.ReadSingle();
					ps[f] = (float.IsFinite( px ) && float.IsFinite( py ) && float.IsFinite( pz ))
						? new Vector3( px, py, pz ) : Vector3.Zero;
					float qx = br.ReadInt16() * InvQ;
					float qy = br.ReadInt16() * InvQ;
					float qz = br.ReadInt16() * InvQ;
					float qw = br.ReadInt16() * InvQ;
					float qLenSq = qx * qx + qy * qy + qz * qz + qw * qw;
					qs[f] = qLenSq > 1e-8f ? new Rotation( qx, qy, qz, qw ).Normal : Rotation.Identity;
				}
				tracks[t] = new Track { BoneIdx = bidx, IsConst = isConst, Pos = ps, Rot = qs };
			}
			seqs[i] = new Sequence
			{
				Name = sname,
				Duration = dur,
				Looping = (flags & 1) != 0,
				IsDelta = (flags & 2) != 0,
				IsPostDelta = (flags & 4) != 0,
				FrameCount = fc,
				Tracks = tracks
			};
		}
		return new ZAnimBank( key, bones, seqs );
	}

	public Sequence FindSequence( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return null;
		return SeqByName.TryGetValue( name, out var exact ) ? exact : null;
	}

	public Sequence FindFirstMatching( params string[] prefixesOrNames )
	{
		foreach ( var p in prefixesOrNames )
		{
			if ( string.IsNullOrEmpty( p ) ) continue;
			if ( SeqByName.TryGetValue( p, out var s ) ) return s;
		}
		foreach ( var p in prefixesOrNames )
		{
			if ( string.IsNullOrEmpty( p ) ) continue;
			foreach ( var s in Sequences )
				if ( s.Name.Contains( p, StringComparison.OrdinalIgnoreCase ) ) return s;
		}
		return null;
	}

	public bool HasGrid3x3( string baseName )
		=> !string.IsNullOrEmpty( baseName ) && EnsureGrid3x3Cache().TryGetValue( baseName, out var g ) && g[4] is not null;

	public void SampleSequenceInto( Sequence seq, float cycle, Vector3[] outPos, Rotation[] outRot, float blendWeight = 1f, bool[] boneMask = null )
	{
		if ( seq is null || seq.FrameCount <= 0 || outPos is null || outRot is null ) return;
		float fPos = Math.Clamp( cycle, 0f, 1f ) * Math.Max( 0, seq.FrameCount - 1 );
		int f0 = Math.Clamp( (int)fPos, 0, seq.FrameCount - 1 );
		int f1 = Math.Min( f0 + 1, seq.FrameCount - 1 );
		float frac = fPos - f0;

		if ( blendWeight >= 0.999f )
		{
			for ( int t = 0; t < seq.Tracks.Length; t++ )
			{
				var tr = seq.Tracks[t];
				int bi = tr.BoneIdx;
				if ( bi < 0 || bi >= outPos.Length ) continue;
				if ( boneMask is not null && (bi >= boneMask.Length || !boneMask[bi]) ) continue;
				if ( tr.IsConst || f0 == f1 )
				{
					int idx = tr.IsConst ? 0 : Math.Min( f0, tr.Pos.Length - 1 );
					outPos[bi] = tr.Pos[idx];
					outRot[bi] = tr.Rot[idx];
				}
				else
				{
					outPos[bi] = Vector3.Lerp( tr.Pos[f0], tr.Pos[f1], frac );
					outRot[bi] = Rotation.Slerp( tr.Rot[f0], tr.Rot[f1], frac );
				}
			}
		}
		else if ( blendWeight > 0.0001f )
		{
			for ( int t = 0; t < seq.Tracks.Length; t++ )
			{
				var tr = seq.Tracks[t];
				int bi = tr.BoneIdx;
				if ( bi < 0 || bi >= outPos.Length ) continue;
				if ( boneMask is not null && (bi >= boneMask.Length || !boneMask[bi]) ) continue;
				int idx = tr.IsConst ? 0 : Math.Min( f0, tr.Pos.Length - 1 );
				var p = (tr.IsConst || f0 == f1) ? tr.Pos[idx] : Vector3.Lerp( tr.Pos[f0], tr.Pos[f1], frac );
				var r = (tr.IsConst || f0 == f1) ? tr.Rot[idx] : Rotation.Slerp( tr.Rot[f0], tr.Rot[f1], frac );
				outPos[bi] = Vector3.Lerp( outPos[bi], p, blendWeight );
				outRot[bi] = Rotation.Slerp( outRot[bi], r, blendWeight );
			}
		}
	}

	public void ResetBuffersToBind( Vector3[] outPos, Rotation[] outRot )
	{
		int n = Math.Min( Bones.Length, Math.Min( outPos.Length, outRot.Length ) );
		for ( int i = 0; i < n; i++ )
		{
			outPos[i] = Bones[i].BindPos;
			outRot[i] = Bones[i].BindRot;
		}
	}

	/// <summary>Bilinearly evaluates a 3x3 directional grid (baseName__0..8; u in [-1,1]=col W..E, v in [-1,1]=row S..N).</summary>
	public float SampleGrid3x3( string baseName, float u, float v, float cycle, Vector3[] outPos, Rotation[] outRot,
		Vector3[] tmpP0, Rotation[] tmpR0, Vector3[] tmpP1, Rotation[] tmpR1, Vector3[] tmpP2, Rotation[] tmpR2 )
	{
		if ( string.IsNullOrEmpty( baseName ) || !EnsureGrid3x3Cache().TryGetValue( baseName, out var grid ) ) return 0.9f;
		float gx = Math.Clamp( u, -1f, 1f ) + 1f; // [0, 2]
		float gy = Math.Clamp( v, -1f, 1f ) + 1f; // [0, 2]
		int c0 = gx >= 1f ? 1 : 0; int c1 = c0 + 1; float tx = gx - c0;
		int r0 = gy >= 1f ? 1 : 0; int r1 = r0 + 1; float ty = gy - r0;

		int i00 = r0 * 3 + c0;
		int i10 = r0 * 3 + c1;
		int i01 = r1 * 3 + c0;
		int i11 = r1 * 3 + c1;
		var sCenter = grid[4];
		var s00 = grid[i00] ?? sCenter;
		var s10 = grid[i10] ?? s00;
		var s01 = grid[i01] ?? s00;
		var s11 = grid[i11] ?? s00;
		if ( s00 is null ) return 0.9f;

		ResetBuffersToBind( outPos, outRot );
		SampleSequenceInto( s00, cycle, outPos, outRot, 1f );
		if ( tx > 0.001f && s10 != s00 )
		{
			ResetBuffersToBind( tmpP0, tmpR0 );
			SampleSequenceInto( s10, cycle, tmpP0, tmpR0, 1f );
			BlendBuffers( outPos, outRot, tmpP0, tmpR0, tx );
		}
		if ( ty > 0.001f && (s01 != s00 || s11 != s10) )
		{
			ResetBuffersToBind( tmpP1, tmpR1 );
			SampleSequenceInto( s01, cycle, tmpP1, tmpR1, 1f );
			if ( tx > 0.001f && s11 != s01 )
			{
				ResetBuffersToBind( tmpP2, tmpR2 );
				SampleSequenceInto( s11, cycle, tmpP2, tmpR2, 1f );
				BlendBuffers( tmpP1, tmpR1, tmpP2, tmpR2, tx );
			}
			BlendBuffers( outPos, outRot, tmpP1, tmpR1, ty );
		}

		// Exclude center idle cell 4 (e.g. walk_all__4 = 9.3s) from cycle duration so slow/accelerating locomotion never runs in slow-motion.
		float w00 = (1f - tx) * (1f - ty);
		float w10 = tx * (1f - ty);
		float w01 = (1f - tx) * ty;
		float w11 = tx * ty;
		float durSum = 0f, wSum = 0f;
		if ( i00 != 4 && s00.Duration > 0.05f ) { durSum += s00.Duration * w00; wSum += w00; }
		if ( i10 != 4 && s10.Duration > 0.05f ) { durSum += s10.Duration * w10; wSum += w10; }
		if ( i01 != 4 && s01.Duration > 0.05f ) { durSum += s01.Duration * w01; wSum += w01; }
		if ( i11 != 4 && s11.Duration > 0.05f ) { durSum += s11.Duration * w11; wSum += w11; }
		if ( wSum > 0.0001f ) return durSum / wSum;
		var fwd = grid[7] ?? grid[1] ?? grid[5] ?? grid[3];
		return fwd is { Duration: > 0.05f } ? fwd.Duration : 0.9f;
	}

	/// <summary>Applies a STUDIO_DELTA 3x3 aimlayer (u in [-1,1]=yaw right..left, v in [-1,1]=pitch up..down) onto pos/rot.</summary>
	public void ApplyDeltaGrid3x3( string baseName, float u, float v, float weight, Vector3[] pos, Rotation[] rot )
	{
		if ( weight <= 0.001f || string.IsNullOrEmpty( baseName ) || !EnsureGrid3x3Cache().TryGetValue( baseName, out var grid ) ) return;
		float gx = Math.Clamp( u, -1f, 1f ) + 1f;
		float gy = Math.Clamp( v, -1f, 1f ) + 1f;
		int c0 = gx >= 1f ? 1 : 0; int c1 = c0 + 1; float tx = gx - c0;
		int r0 = gy >= 1f ? 1 : 0; int r1 = r0 + 1; float ty = gy - r0;

		float w00 = (1f - tx) * (1f - ty) * weight;
		float w10 = tx * (1f - ty) * weight;
		float w01 = (1f - tx) * ty * weight;
		float w11 = tx * ty * weight;
		ApplyDeltaCell( grid[r0 * 3 + c0], w00, pos, rot );
		ApplyDeltaCell( grid[r0 * 3 + c1], w10, pos, rot );
		ApplyDeltaCell( grid[r1 * 3 + c0], w01, pos, rot );
		ApplyDeltaCell( grid[r1 * 3 + c1], w11, pos, rot );
	}

	private static void ApplyDeltaCell( Sequence seq, float w, Vector3[] pos, Rotation[] rot )
	{
		if ( w <= 0.001f || seq is null || seq.FrameCount <= 0 ) return;
		bool post = seq.IsPostDelta || seq.IsDelta;
		for ( int t = 0; t < seq.Tracks.Length; t++ )
		{
			var tr = seq.Tracks[t];
			int bi = tr.BoneIdx;
			if ( bi < 0 || bi >= pos.Length ) continue;
			pos[bi] += tr.Pos[0] * w;
			var dq = Rotation.Slerp( Rotation.Identity, tr.Rot[0], w );
			rot[bi] = (post ? (rot[bi] * dq) : (dq * rot[bi])).Normal;
		}
	}

	public static void BlendBuffers( Vector3[] dstP, Rotation[] dstR, Vector3[] srcP, Rotation[] srcR, float t )
	{
		int n = Math.Min( dstP.Length, srcP.Length );
		for ( int i = 0; i < n; i++ )
		{
			dstP[i] = Vector3.Lerp( dstP[i], srcP[i], t );
			dstR[i] = Rotation.Slerp( dstR[i], srcR[i], t );
		}
	}
}

/// <summary>
/// Lightweight per-weapon animation player supporting exact Z-City PlayAnim timing (start/duration/loop/reverse),
/// smooth cross-fade, bone scale hiding (HiddenBones / mag drop / grenade pin & spoon), slide displacement,
/// and direct SceneModel.SetBoneWorldTransform + live bone array output for TPIK.
/// </summary>
public sealed class ZAnimPlayer
{
	public ZAnimBank Bank { get; private set; }
	public Model BoundModel { get; private set; }
	public ZAnimBank.Sequence Current { get; private set; }
	public float Cycle { get; private set; }
	public float Duration { get; private set; } = 1f;
	public bool Looping { get; private set; } = true;
	public bool Reverse { get; private set; }
	public float EndTime { get; private set; }
	public float PauseUntil { get; set; }
	public bool IsFinished => !Looping && Current is not null
		&& (_stagedMode == StagedPlaybackMode.None || Time.Now >= PauseUntil)
		&& (Reverse ? Cycle <= 0.001f : Cycle >= 0.999f);
	public string CurrentName => Current?.Name ?? "";

	private enum StagedPlaybackMode
	{
		None,
		ReverseAfterPause,
		SlowForwardAfterPause,
	}

	private StagedPlaybackMode _stagedMode = StagedPlaybackMode.None;
	private float _stagedBaseDuration = 0.5f;
	private float _stagedSlowRate = 1f;
	private float _stagedSlowUntil;
	private float _stagedFinalRate = 1f;

	// Cached mapping from Model bone index <-> Bank bone index
	private int[] _bankToModel = [];
	private int[] _modelToBank = [];
	private Vector3[] _localPos = [];
	private Rotation[] _localRot = [];
	private Vector3[] _prevPos = [];
	private Rotation[] _prevRot = [];
	private Transform[] _modelSpace = [];
	private Transform[] _worldSpace = [];
	private Transform[] _bindModelSpace = [];
	private Transform[] _bankWorld = [];
	private bool[] _bankHidden = [];
	private float _lastRootScale = 1f;
	private float _blendStart = -10f;
	private float _blendDur = 0.08f;
	private bool _hasPrev;
	private float _lastEvalTime;

	private readonly Dictionary<int, float> _hiddenBones = new(); // bank bone index -> scale (0 = hidden)
	private readonly Dictionary<int, Vector3> _bonePosOffsets = new(); // bank bone index -> local offset
	private readonly Dictionary<int, Rotation> _boneRotOffsets = new();

	public Transform[] ModelSpaceBones => _modelSpace;
	public Transform[] WorldSpaceBones => _worldSpace;

	private void ClearStagedPlayback()
	{
		_stagedMode = StagedPlaybackMode.None;
		_stagedSlowRate = 1f;
		_stagedSlowUntil = 0f;
		_stagedFinalRate = 1f;
	}

	public void Unbind()
	{
		Bank = null;
		BoundModel = null;
		Current = null;
		_hasPrev = false;
		PauseUntil = 0f;
		Reverse = false;
		ClearStagedPlayback();
		_lastEvalTime = 0f;
		_hiddenBones.Clear();
		_bonePosOffsets.Clear();
		_boneRotOffsets.Clear();
		_bankToModel = [];
		_modelToBank = [];
		_worldSpace = [];
		_modelSpace = [];
		_bindModelSpace = [];
		_bankWorld = [];
		_bankHidden = [];
		_lastRootScale = 1f;
	}

	public bool Bind( Model model, string explicitSourcePath = null )
	{
		if ( model is null || model.IsError || model.BoneCount <= 0 )
		{
			Unbind();
			return false;
		}
		string srcPath = !string.IsNullOrEmpty( explicitSourcePath ) ? explicitSourcePath : model.ResourcePath;
		string targetKey = ZAnimBank.ModelPathToKey( srcPath );
		if ( BoundModel == model && Bank is not null && string.Equals( Bank.Key, targetKey, StringComparison.OrdinalIgnoreCase ) )
		{
			PauseUntil = 0f;
			Reverse = false;
			ClearStagedPlayback();
			_hasPrev = false;
			_lastEvalTime = Time.Now;
			return true;
		}

		BoundModel = model;
		Bank = ZAnimBank.GetForModel( srcPath );
		Current = null;
		_hasPrev = false;
		PauseUntil = 0f;
		Reverse = false;
		ClearStagedPlayback();
		_lastEvalTime = Time.Now;
		_hiddenBones.Clear();
		_bonePosOffsets.Clear();
		_boneRotOffsets.Clear();
		if ( Bank is null ) return false;

		int nb = Bank.Bones.Length;
		int mb = model.BoneCount;
		_bankToModel = new int[nb];
		_modelToBank = new int[mb];
		Array.Fill( _bankToModel, -1 );
		Array.Fill( _modelToBank, -1 );
		foreach ( var b in model.Bones.AllBones )
		{
			if ( string.IsNullOrEmpty( b.Name ) ) continue;
			if ( Bank.BoneByName.TryGetValue( b.Name, out int bi )
				|| Bank.BoneByName.TryGetValue( ZBoneUtil.Sanitize( b.Name ), out bi ) )
			{
				_bankToModel[bi] = b.Index;
				_modelToBank[b.Index] = bi;
			}
		}
		_localPos = new Vector3[nb];
		_localRot = new Rotation[nb];
		_prevPos = new Vector3[nb];
		_prevRot = new Rotation[nb];
		_modelSpace = new Transform[mb];
		_worldSpace = new Transform[mb];
		_bindModelSpace = ZValveBipedRetarget.GetBindModelSpace( model );
		_bankWorld = new Transform[nb];
		_bankHidden = new bool[nb];
		_lastRootScale = 1f;
		for ( int mi = 0; mi < mb; mi++ )
		{
			var bTx = (mi < _bindModelSpace.Length && IsValidRot( _bindModelSpace[mi].Rotation ))
				? _bindModelSpace[mi].WithScale( 1f )
				: global::Transform.Zero.WithScale( 1f );
			_modelSpace[mi] = bTx;
			_worldSpace[mi] = bTx;
		}
		ResetToBind();
		return true;
	}

	private void ResetToBind()
	{
		if ( Bank is null ) return;
		for ( int i = 0; i < Bank.Bones.Length; i++ )
		{
			_localPos[i] = Bank.Bones[i].BindPos;
			_localRot[i] = Bank.Bones[i].BindRot;
		}
	}

	public void ClearBoneOverrides()
	{
		_hiddenBones.Clear();
		_bonePosOffsets.Clear();
		_boneRotOffsets.Clear();
	}

	public void SetBoneHidden( string nameOrIndex, bool hidden )
	{
		int bi = ResolveBankBone( nameOrIndex );
		if ( bi < 0 ) return;
		if ( hidden ) _hiddenBones[bi] = 0.0001f;
		else _hiddenBones.Remove( bi );
	}

	public void SetBonePosOffset( string nameOrIndex, Vector3 offset )
	{
		int bi = ResolveBankBone( nameOrIndex );
		if ( bi < 0 ) return;
		if ( offset.LengthSquared < 0.000001f ) _bonePosOffsets.Remove( bi );
		else _bonePosOffsets[bi] = offset;
	}

	public void SetBoneRotOffset( string nameOrIndex, Rotation rot )
	{
		int bi = ResolveBankBone( nameOrIndex );
		if ( bi < 0 ) return;
		_boneRotOffsets[bi] = rot;
	}

	public int ResolveBankBone( string nameOrIndex )
	{
		if ( Bank is null || string.IsNullOrEmpty( nameOrIndex ) ) return -1;
		if ( Bank.BoneByName.TryGetValue( nameOrIndex, out int bi ) ) return bi;
		string san = ZBoneUtil.Sanitize( nameOrIndex );
		if ( !ReferenceEquals( san, nameOrIndex ) && Bank.BoneByName.TryGetValue( san, out bi ) ) return bi;
		if ( int.TryParse( nameOrIndex, out int idx ) && idx >= 0 && idx < Bank.Bones.Length ) return idx;
		return -1;
	}

	public bool Play( string seqName, float duration = 0f, bool looping = false, bool reverse = false, float blend = 0.06f, float startOffset = 0f )
	{
		if ( Bank is null ) return false;
		var seq = Bank.FindSequence( seqName );
		if ( seq is null ) return false;
		return Play( seq, duration, looping, reverse, blend, startOffset );
	}

	public bool Play( ZAnimBank.Sequence seq, float duration = 0f, bool looping = false, bool reverse = false, float blend = 0.06f, float startOffset = 0f )
	{
		if ( Bank is null || seq is null ) return false;
		if ( Current is not null && blend > 0.001f )
		{
			Array.Copy( _localPos, _prevPos, _localPos.Length );
			Array.Copy( _localRot, _prevRot, _localRot.Length );
			_hasPrev = true;
			_blendStart = Time.Now;
			_blendDur = blend;
		}
		else
		{
			_hasPrev = false;
		}
		Current = seq;
		Duration = duration > 0.001f ? duration : MathF.Max( seq.Duration, 0.01f );
		Looping = looping;
		Reverse = reverse;
		PauseUntil = 0f;
		ClearStagedPlayback();
		_stagedBaseDuration = Duration;
		_lastEvalTime = Time.Now;
		EndTime = Time.Now + Duration - startOffset;
		float startFrac = Math.Clamp( startOffset / Duration, 0f, 1f );
		Cycle = reverse ? (1f - startFrac) : startFrac;
		return true;
	}

	public void PlayIdleFallback( Dictionary<string, string> animList = null )
	{
		if ( Bank is null ) return;
		if ( animList is not null && animList.TryGetValue( "idle", out var n ) )
		{
			// On TFA/INS2 rigs (e.g. c_akm_bw), "idle" is an A-pose stub while "base_idle" is the real held pose.
			if ( n.Equals( "idle", StringComparison.OrdinalIgnoreCase ) && Bank.SeqByName.TryGetValue( "base_idle", out var bi ) )
			{
				Play( bi, 0f, true, false, 0.08f );
				return;
			}
			if ( Play( n, 0f, true, false, 0.08f ) ) return;
		}
		var s = Bank.FindFirstMatching( "base_idle", "idle", "idle01", "idle1", "idle_empty", "ref" ) ?? (Bank.Sequences.Length > 0 ? Bank.Sequences[0] : null);
		if ( s is not null ) Play( s, 0f, true, false, 0.08f );
	}

	public void ReverseCurrent( float speedScale = 1f )
	{
		if ( Current is null ) return;
		ClearStagedPlayback();
		Reverse = !Reverse;
		Duration = MathF.Max( Duration * speedScale, 0.05f );
		_stagedBaseDuration = Duration;
		float rem = Reverse ? Cycle : (1f - Cycle);
		EndTime = Time.Now + rem * Duration;
	}

	/// <summary>
	/// Exact weapon_melee.lua:1201-1222 hard-impact timing:
	/// freezes Cycle dead for pauseSec at the strike spot, then reverses Cycle -> 0 at slowReverseRate
	/// for slowReverseDur before finishing recovery at recoveryReverseRate.
	/// </summary>
	public void StopAndReverseAfterPause( float pauseSec, float slowReverseRate = 0.20f, float slowReverseDur = 0.20f, float recoveryReverseRate = 0.80f )
	{
		if ( Current is null ) return;
		float p = MathF.Max( pauseSec, 0f );
		float sRate = MathF.Max( slowReverseRate, 0.01f );
		float sDur = MathF.Max( slowReverseDur, 0f );
		float rRate = MathF.Max( recoveryReverseRate, 0.01f );
		float now = Time.Now;

		Looping = false;
		Reverse = true;
		PauseUntil = now + p;
		_stagedMode = StagedPlaybackMode.ReverseAfterPause;
		_stagedBaseDuration = MathF.Max( _stagedBaseDuration > 0.001f ? _stagedBaseDuration : Duration, 0.05f );
		_stagedSlowRate = sRate;
		_stagedSlowUntil = PauseUntil + sDur;
		_stagedFinalRate = rRate;
		_lastEvalTime = now;

		float slowCycleDelta = (sDur * sRate) / _stagedBaseDuration;
		float estReverseDur = Cycle <= slowCycleDelta
			? (Cycle * _stagedBaseDuration / sRate)
			: (sDur + (Cycle - slowCycleDelta) * _stagedBaseDuration / rRate);
		EndTime = PauseUntil + estReverseDur;
	}

	/// <summary>
	/// Exact weapon_melee.lua:1224-1244 soft-flesh timing:
	/// freezes Cycle dead for pauseSec in flesh, then finishes forward to Cycle = 1 at followThroughRate.
	/// </summary>
	public void StopAndSlowForwardAfterPause( float pauseSec, float followThroughRate = 0.67f )
	{
		if ( Current is null ) return;
		float p = MathF.Max( pauseSec, 0f );
		float fRate = MathF.Max( followThroughRate, 0.01f );
		float now = Time.Now;

		Looping = false;
		Reverse = false;
		PauseUntil = now + p;
		_stagedMode = StagedPlaybackMode.SlowForwardAfterPause;
		_stagedBaseDuration = MathF.Max( _stagedBaseDuration > 0.001f ? _stagedBaseDuration : Duration, 0.05f );
		_stagedSlowRate = fRate;
		_stagedSlowUntil = PauseUntil;
		_stagedFinalRate = fRate;
		_lastEvalTime = now;

		float estRemDur = MathF.Max( 1f - Cycle, 0f ) * _stagedBaseDuration / fRate;
		EndTime = PauseUntil + estRemDur;
	}

	public void SetCycle( float cycle ) => Cycle = Math.Clamp( cycle, 0f, 1f );

	/// <summary>Advances cycle (unless paused), evaluates FK, writes SceneModel.SetBoneWorldTransform, returns WorldSpaceBones.</summary>
	public Transform[] EvaluateAndApply( SkinnedModelRenderer smr, Transform rootWorld, float? explicitCycle = null )
	{
		if ( Bank is null || BoundModel is null || !smr.IsValid() || smr.Model != BoundModel ) return null;
		var sceneModel = smr.SceneModel;
		int modelBoneCount = sceneModel?.Model?.BoneCount ?? 0;
		if ( sceneModel is null || modelBoneCount <= 0 ) return null;

		if ( explicitCycle.HasValue )
		{
			Cycle = Math.Clamp( explicitCycle.Value, 0f, 1f );
		}
		else if ( Current is not null )
		{
			float now = Time.Now;
			if ( _stagedMode != StagedPlaybackMode.None )
			{
				if ( now >= PauseUntil )
				{
					float prev = _lastEvalTime > 0f ? _lastEvalTime : PauseUntil;
					float tStart = MathF.Max( prev, PauseUntil );
					float tEnd = now;
					if ( tEnd - tStart > 0.1f )
						tStart = tEnd - 0.1f;
					if ( tEnd > tStart )
					{
						float dtSlow = MathF.Max( 0f, MathF.Min( tEnd, _stagedSlowUntil ) - tStart );
						float dtFast = MathF.Max( 0f, tEnd - MathF.Max( tStart, _stagedSlowUntil ) );
						float dCycle = (dtSlow * _stagedSlowRate + dtFast * _stagedFinalRate) / MathF.Max( _stagedBaseDuration, 0.05f );
						Cycle = _stagedMode == StagedPlaybackMode.ReverseAfterPause
							? Math.Clamp( Cycle - dCycle, 0f, 1f )
							: Math.Clamp( Cycle + dCycle, 0f, 1f );
					}
				}
			}
			else if ( now < PauseUntil )
			{
				// Shift EndTime forward while hitstop-paused so resuming never snaps/teleports the swing cycle
				if ( _lastEvalTime > 0f )
					EndTime += Math.Clamp( now - _lastEvalTime, 0f, 0.1f );
			}
			else
			{
				if ( _lastEvalTime > 0f && _lastEvalTime < PauseUntil )
					EndTime += Math.Clamp( PauseUntil - _lastEvalTime, 0f, 0.1f );
				if ( Looping )
				{
					float elapsed = now - (EndTime - Duration);
					float raw = Duration > 0.001f ? ((elapsed % Duration) + Duration) % Duration / Duration : 0f;
					Cycle = Reverse ? (1f - raw) : raw;
				}
				else
				{
					float raw = 1f - Math.Clamp( (EndTime - now) / MathF.Max( Duration, 0.001f ), 0f, 1f );
					Cycle = Reverse ? (1f - raw) : raw;
				}
			}
		}
		_lastEvalTime = Time.Now;

		ResetToBind();
		if ( Current is not null && Current.FrameCount > 0 )
		{
			float fPos = Cycle * Math.Max( 0, Current.FrameCount - 1 );
			int f0 = Math.Clamp( (int)fPos, 0, Current.FrameCount - 1 );
			int f1 = Math.Min( f0 + 1, Current.FrameCount - 1 );
			float frac = fPos - f0;

			foreach ( var tr in Current.Tracks )
			{
				int bi = tr.BoneIdx;
				if ( bi < 0 || bi >= _localPos.Length ) continue;
				if ( tr.IsConst || f0 == f1 )
				{
					int idx = tr.IsConst ? 0 : Math.Min( f0, tr.Pos.Length - 1 );
					_localPos[bi] = tr.Pos[idx];
					_localRot[bi] = tr.Rot[idx];
				}
				else
				{
					_localPos[bi] = Vector3.Lerp( tr.Pos[f0], tr.Pos[f1], frac );
					_localRot[bi] = Rotation.Slerp( tr.Rot[f0], tr.Rot[f1], frac );
				}
			}
		}

		// Cross-fade from previous pose
		if ( _hasPrev )
		{
			float ba = Math.Clamp( (Time.Now - _blendStart) / MathF.Max( _blendDur, 0.001f ), 0f, 1f );
			if ( ba >= 0.999f )
			{
				_hasPrev = false;
			}
			else
			{
				float ease = ZMath.InOutSine( ba );
				for ( int i = 0; i < _localPos.Length; i++ )
				{
					_localPos[i] = Vector3.Lerp( _prevPos[i], _localPos[i], ease );
					_localRot[i] = Rotation.Slerp( _prevRot[i], _localRot[i], ease );
				}
			}
		}

		// Forward kinematics in model space + persistent SetBoneOverride (evaluated atomically by SceneAnimationSystem at Stage.UpdateBones(0))
		int nb = Bank.Bones.Length;
		var bankWorld = _bankWorld;
		if ( _bankHidden is null || _bankHidden.Length != nb ) _bankHidden = new bool[nb];
		float rootSc = MathF.Max( float.IsFinite( rootWorld.Scale.x ) ? rootWorld.Scale.x : 1f, 0.0001f );
		_lastRootScale = rootSc;
		var rootRot = IsValidRot( rootWorld.Rotation ) ? rootWorld.Rotation.Normal : Rotation.Identity;
		var rootPos = IsFiniteVec( rootWorld.Position ) ? rootWorld.Position : Vector3.Zero;
		var rootUnscaled = new Transform( rootPos, rootRot, rootSc );
		for ( int i = 0; i < nb; i++ )
		{
			int p = Bank.Bones[i].Parent;
			var lp = _localPos[i];
			var lr = _localRot[i];
			if ( _bonePosOffsets.TryGetValue( i, out var po ) ) lp += po;
			if ( _boneRotOffsets.TryGetValue( i, out var ro ) ) lr *= ro;
			if ( !IsFiniteVec( lp ) ) lp = Bank.Bones[i].BindPos;
			if ( !IsValidRot( lr ) ) lr = Bank.Bones[i].BindRot;
			else lr = lr.Normal;

			bool hidden = _hiddenBones.TryGetValue( i, out var hs );
			float sc = hidden ? hs : 1f;
			bool hasParent = p >= 0 && p < i;
			if ( hasParent && _bankHidden[p] ) hidden = true;
			_bankHidden[i] = hidden;

			Transform wt;
			if ( hasParent )
			{
				wt = bankWorld[p].WithScale( rootSc ).ToWorld( new Transform( lp, lr, sc ) );
				wt.Scale = hidden ? (0.0001f * rootSc) : (sc * rootSc);
			}
			else
			{
				wt = rootUnscaled.ToWorld( new Transform( lp, lr, sc ) );
				wt.Scale = hidden ? (0.0001f * rootSc) : (sc * rootSc);
			}
			bankWorld[i] = wt;

			int mi = _bankToModel[i];
			if ( mi >= 0 && mi < _worldSpace.Length && mi < modelBoneCount )
			{
				// Keep unscaled transform in _worldSpace so TPIK/FakeViewBob still read hidden arm/hand bones cleanly
				var unscaled = wt.WithScale( rootSc );
				_worldSpace[mi] = unscaled;
				_modelSpace[mi] = rootUnscaled.ToLocal( unscaled );
				var loc = rootUnscaled.ToLocal( wt );
				loc.Scale = hidden ? 0.0001f : sc;
				if ( IsFiniteVec( loc.Position ) && IsValidRot( loc.Rotation ) )
				{
					loc.Rotation = loc.Rotation.Normal;
					sceneModel.SetBoneOverride( mi, in loc );
				}
			}
		}
		// Keep any model bones absent from Bank at valid bind-pose transforms (never Transform.Zero invalid quaternion!)
		for ( int mi = 0; mi < _modelToBank.Length && mi < _worldSpace.Length; mi++ )
		{
			if ( _modelToBank[mi] >= 0 ) continue;
			var bTx = (mi < _bindModelSpace.Length && IsValidRot( _bindModelSpace[mi].Rotation ))
				? _bindModelSpace[mi].WithScale( 1f )
				: global::Transform.Zero.WithScale( 1f );
			_modelSpace[mi] = bTx;
			_worldSpace[mi] = rootUnscaled.ToWorld( bTx ).WithScale( rootSc );
		}
		return _worldSpace;
	}

	private static bool IsFiniteVec( Vector3 v )
		=> float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	private static bool IsValidRot( Rotation r )
	{
		float l2 = r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w;
		return float.IsFinite( l2 ) && l2 > 1e-6f;
	}

	public bool TryGetBoneWorld( string nameOrIndex, out Transform tx )
	{
		int bi = ResolveBankBone( nameOrIndex );
		if ( bi >= 0 && bi < _bankToModel.Length )
		{
			int mi = _bankToModel[bi];
			if ( mi >= 0 && mi < _worldSpace.Length && IsValidRot( _worldSpace[mi].Rotation ) )
			{
				tx = _worldSpace[mi];
				return true;
			}
			// Fallback to animated _bankWorld when s&box's .vmdl importer stripped an unweighted attachment bone (e.g. jnt_l_weapon on v_item_bread.mdl)
			if ( bi < _bankWorld.Length && IsValidRot( _bankWorld[bi].Rotation ) )
			{
				tx = _bankWorld[bi].WithScale( _lastRootScale );
				return true;
			}
		}
		tx = global::Transform.Zero;
		return false;
	}
}

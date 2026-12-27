namespace ZCity;

public sealed partial class ZFearStalker : Component
{
	[Sync( SyncFlags.FromHost )] public Guid TargetId { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsRushing { get; set; }

	private bool _appliedRushSeq;
	private Model _appliedSeqModel;
	private SkinnedModelRenderer _smr;

	public static bool IsFearRoundActive()
	{
		var gm = ZGameManager.Current;
		if ( !gm.IsValid() ) return false;
		bool isFearMode = gm.ModeId == ZGameModeId.HomicideFear
			|| (gm.ModeId == ZGameModeId.Homicide && gm.HomicideSubMode == ZHomicideSubMode.Fear);
		return isFearMode && gm.State == ZRoundState.Active;
	}

	private bool CanLocalSee()
	{
		if ( Application.IsDedicatedServer || !IsFearRoundActive() ) return false;
		var local = ZPlayer.Local;
		if ( !local.IsValid() || !local.Organism.IsValid() || !local.Organism.Alive ) return true;
		return TargetId != Guid.Empty && local.GameObject.Id == TargetId;
	}

	private static void ApplyStalkerSequence( SkinnedModelRenderer smr, bool rushing )
	{
		if ( !smr.IsValid() || smr.Model is null ) return;
		var names = smr.Sequence.SequenceNames?.ToList();
		if ( names is null || names.Count == 0 ) return;

		string[] preferred = rushing
			? [ "run_all_01", "run_all", "sprint_all", "melee_attack", "attack", "walk_all" ]
			: [ "idle_subtle", "idle_all_01", "idle_all", "idle_angry", "idle" ];

		string chosen = null;
		foreach ( var cand in preferred )
		{
			foreach ( var n in names )
			{
				if ( string.Equals( n, cand, StringComparison.OrdinalIgnoreCase ) ) { chosen = n; break; }
			}
			if ( chosen is not null ) break;
		}
		if ( chosen is null )
		{
			string needle = rushing ? "run" : "idle";
			foreach ( var n in names )
			{
				if ( n.Contains( needle, StringComparison.OrdinalIgnoreCase ) ) { chosen = n; break; }
			}
		}
		chosen ??= names[0];

		smr.Sequence.Name = chosen;
		smr.Sequence.Looping = true;
		smr.Sequence.PlaybackRate = rushing ? 1.45f : 0.85f;
	}

	protected override void OnAwake()
	{
		Server_OnAwake();
	}

	protected override void OnStart()
	{
		Server_OnStart();
		_smr = GetComponent<SkinnedModelRenderer>();
		if ( _smr.IsValid() )
		{
			_smr.RenderType = ModelRenderer.ShadowRenderType.Off;
			var blackMat = Material.Load( "materials/dev/primary_black.vmat" );
			if ( blackMat is not null ) _smr.MaterialOverride = blackMat;
			_smr.Tint = Color.Black;
			_smr.Enabled = CanLocalSee();
			ApplyStalkerSequence( _smr, IsRushing );
			_appliedRushSeq = IsRushing;
			_appliedSeqModel = _smr.Model;
		}
	}

	[Rpc.Broadcast]
	private void PlayCryRpc( Vector3 pos )
	{
		if ( !CanLocalSee() ) return;
		if ( !ZGModContent.TryPlayMountedSound( ZGModAssets.SndCryStalker, pos, 0.55f, Game.Random.Float( 0.85f, 0.98f ), 1400f ) )
			ZMath.PlaySound3D( ZSounds.Gasp, pos, 0.45f, 0.7f );
	}

	[Rpc.Broadcast]
	private void PlayScreamRpc( Vector3 pos )
	{
		if ( !CanLocalSee() ) return;
		if ( !ZGModContent.TryPlayMountedSound( ZGModAssets.SndLurkerScream, pos, 0.95f, 1.0f, 1800f ) )
			ZMath.PlaySound3D( ZSounds.Tinnitus, pos, 0.65f, 0.85f );
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer )
		{
			if ( !_smr.IsValid() ) _smr = GetComponent<SkinnedModelRenderer>();
			if ( _smr.IsValid() )
			{
				bool vis = CanLocalSee();
				if ( _smr.Enabled != vis ) _smr.Enabled = vis;
				if ( _appliedRushSeq != IsRushing || _appliedSeqModel != _smr.Model )
				{
					ApplyStalkerSequence( _smr, IsRushing );
					_appliedRushSeq = IsRushing;
					_appliedSeqModel = _smr.Model;
				}
			}
		}

		Server_OnUpdate();
	}
}

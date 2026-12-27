namespace ZCity;

public enum ZDebugTraceKind : byte
{
	Primary = 0,
	Penetration = 1,
	Ricochet = 2,
	FleshHit = 3,
	Melee = 4,
	Shrapnel = 5,
	Blast = 6
}

/// <summary>
/// Strictly Host / Admin-only 3D visual debugger for anatomical organ OBB hitboxes
/// and firearm muzzle / bullet trajectory traces. Non-admins NEVER render or receive debug visuals.
/// </summary>
public sealed partial class ZHostDebugOverlay : Component
{
	private struct BulletTraceEntry
	{
		public Vector3 Start;
		public Vector3 End;
		public Vector3 MuzzleOrigin;
		public ZDebugTraceKind Kind;
		public string Label;
		public float CreatedAt;
		public bool ShowMuzzle;
	}

	private struct LagCompGhostEntry
	{
		public Vector3 Center;
		public Vector3 HalfSize;
		public Rotation Rot;
		public Vector3 HeadPos;
		public float HeadRadius;
		public Vector3 LivePos;
		public float RewindMs;
		public string Label;
		public float CreatedAt;
	}

	private const int MaxTraces = 512;
	private const int MaxGhosts = 32;
	private const float TraceLifetime = 10f;
	private static readonly BulletTraceEntry[] _traces = new BulletTraceEntry[MaxTraces];
	private static int _traceHead;
	private static int _traceCount;
	private static readonly LagCompGhostEntry[] _ghosts = new LagCompGhostEntry[MaxGhosts];
	private static int _ghostHead;
	private static int _ghostCount;

	/// <summary>
	/// Records a bullet or melee segment locally on Host/Admin clients (called directly on Host or via admin-gated RPC).
	/// </summary>
	public static void RecordLocalTrace(
		Vector3 start,
		Vector3 end,
		Vector3 muzzleOrigin,
		ZDebugTraceKind kind,
		string label = "",
		bool showMuzzle = false )
	{
		if ( Application.IsDedicatedServer || !ZGameManager.IsAdminUiAllowed() || !ZConVars.DebugBallistics )
			return;
		if ( !float.IsFinite( start.x ) || !float.IsFinite( end.x ) ) return;

		_traces[_traceHead] = new BulletTraceEntry
		{
			Start = start,
			End = end,
			MuzzleOrigin = muzzleOrigin,
			Kind = kind,
			Label = label ?? "",
			CreatedAt = Time.Now,
			ShowMuzzle = showMuzzle
		};
		_traceHead = (_traceHead + 1) % MaxTraces;
		if ( _traceCount < MaxTraces ) _traceCount++;
	}

	public static void RecordLocalLagCompGhost(
		Vector3 center,
		Vector3 halfSize,
		Rotation rot,
		Vector3 headPos,
		float headRadius,
		Vector3 livePos,
		float rewindMs,
		string label = "" )
	{
		if ( Application.IsDedicatedServer || !ZGameManager.IsAdminUiAllowed() || !ZConVars.DebugBallistics )
			return;
		if ( !float.IsFinite( center.x ) || !float.IsFinite( headPos.x ) ) return;

		_ghosts[_ghostHead] = new LagCompGhostEntry
		{
			Center = center,
			HalfSize = halfSize,
			Rot = rot,
			HeadPos = headPos,
			HeadRadius = Math.Clamp( headRadius, 2f, 12f ),
			LivePos = livePos,
			RewindMs = rewindMs,
			Label = label ?? "",
			CreatedAt = Time.Now
		};
		_ghostHead = (_ghostHead + 1) % MaxGhosts;
		if ( _ghostCount < MaxGhosts ) _ghostCount++;
	}

	public static void ClearTraces()
	{
		_traceHead = 0;
		_traceCount = 0;
		_ghostHead = 0;
		_ghostCount = 0;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;

		// Hard security gate: non-admins can NEVER see debug overlays or spawn markers even if they toggle convars locally!
		if ( !ZGameManager.IsAdminUiAllowed() )
		{
			if ( ZConVars.DebugOrganHitboxes ) ZConVars.DebugOrganHitboxes = false;
			if ( ZConVars.DebugBallistics ) ZConVars.DebugBallistics = false;
			if ( ZConVars.SpawnEditorEnabled ) ZConVars.SpawnEditorEnabled = false;
			if ( _traceCount > 0 ) ClearTraces();
			return;
		}

		bool showOrgans = ZConVars.DebugOrganHitboxes;
		bool showBallistics = ZConVars.DebugBallistics;
		bool showSpawns = ZConVars.SpawnEditorEnabled;
		if ( !showOrgans && !showBallistics && !showSpawns ) return;

		var cam = Scene.Camera;
		Vector3 camPos = cam.IsValid() ? cam.WorldPosition : Vector3.Zero;

		if ( showOrgans )
			DrawAllOrganHitboxes( camPos );

		if ( showBallistics )
			DrawBallisticsDebug( camPos );

		if ( showSpawns )
			DrawSpawnEditorOverlay( camPos );
	}

	private void DrawSpawnEditorOverlay( Vector3 camPos )
	{
		var customSpawns = ZCustomSpawnStore.GetSyncedClientSpawns();
		var selectedKind = ZConVars.SpawnEditorKind;
		bool filterOnly = ZConVars.SpawnEditorFilterOnly;

		// Count per-kind index for crisp numbering
		var kindCounters = new Dictionary<ZSpawnKind, int>();
		for ( int i = 0; i < customSpawns.Count; i++ )
		{
			var r = customSpawns[i];
			if ( r is null ) continue;
			var k = ZCustomSpawnStore.NormalizeToSimpleKind( r.SpawnKind );
			int num = kindCounters.GetValueOrDefault( k ) + 1;
			kindCounters[k] = num;
			if ( filterOnly && k != selectedKind ) continue;

			var pos = r.Position;
			if ( camPos.DistanceSquared( pos ) > 4200f * 4200f ) continue;

			var meta = ZCustomSpawnStore.GetMeta( k );
			bool isSelected = k == selectedKind;
			Color col = isSelected ? meta.Color : meta.Color.WithAlpha( 0.65f );
			bool isLoot = k is ZSpawnKind.LootAny or ZSpawnKind.LootMed or ZSpawnKind.LootFood or ZSpawnKind.LootWeapon or ZSpawnKind.LootArmor;
			bool isBomb = k is ZSpawnKind.BombSiteA or ZSpawnKind.BombSiteB;

			if ( isLoot )
			{
				var lbox = new BBox( new Vector3( -10f, -10f, 0f ), new Vector3( 10f, 10f, 18f ) );
				DebugOverlay.Box( lbox, col, 0f, new Transform( pos, r.Rotation ), overlay: false );
				DebugOverlay.Sphere( new Sphere( pos + Vector3.Up * 9f, 5f ), col, 0f, global::Transform.Zero, overlay: false );
			}
			else if ( isBomb )
			{
				var bbox = new BBox( new Vector3( -36f, -36f, 0f ), new Vector3( 36f, 36f, 48f ) );
				DebugOverlay.Box( bbox, col, 0f, new Transform( pos, r.Rotation ), overlay: false );
				DebugOverlay.Line( pos + Vector3.Up * 4f, pos + Vector3.Up * 84f, col, 0f, global::Transform.Zero, overlay: false );
			}
			else
			{
				var pbox = new BBox( new Vector3( -10f, -10f, 0f ), new Vector3( 10f, 10f, 72f ) );
				DebugOverlay.Box( pbox, col, 0f, new Transform( pos, r.Rotation ), overlay: false );
				var fwd = r.Rotation.Forward;
				var arrowStart = pos + Vector3.Up * 36f;
				var arrowEnd = arrowStart + fwd * 28f;
				DebugOverlay.Line( arrowStart, arrowEnd, col, 0f, global::Transform.Zero, overlay: false );
				DebugOverlay.Sphere( new Sphere( arrowEnd, 2.2f ), col, 0f, global::Transform.Zero, overlay: false );
			}

			if ( camPos.DistanceSquared( pos ) < 1600f * 1600f )
			{
				float labelZ = isLoot ? 24f : isBomb ? 58f : 78f;
				DebugOverlay.Text( pos + Vector3.Up * labelZ, $"{meta.ShortLabel} #{num}", isSelected ? 12f : 10f, TextFlag.Center, col, 0f, overlay: true );
			}
		}

		// Live crosshair aim placement ghost for [F6]
		var lp = ZPlayer.Local;
		if ( lp.IsValid() && lp.Organism is { Alive: true } )
		{
			var eye = lp.GetEyeTransform();
			var tr = Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 2400f )
				.IgnoreGameObjectHierarchy( lp.GameObject )
				.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
				.Run();
			if ( tr.Hit )
			{
				var selMeta = ZCustomSpawnStore.GetMeta( selectedKind );
				float pulse = 0.65f + 0.35f * MathF.Sin( Time.Now * 8f );
				var ghostCol = selMeta.Color.WithAlpha( pulse );
				var ghostPos = tr.HitPosition + Vector3.Up * 2f;
				var ghostRot = Rotation.FromYaw( lp.LocalEyeAngles.yaw );
				bool isLoot = selectedKind is ZSpawnKind.LootAny or ZSpawnKind.LootMed or ZSpawnKind.LootFood;
				var gbox = isLoot
					? new BBox( new Vector3( -10f, -10f, 0f ), new Vector3( 10f, 10f, 18f ) )
					: new BBox( new Vector3( -10f, -10f, 0f ), new Vector3( 10f, 10f, 72f ) );
				DebugOverlay.Box( gbox, ghostCol, 0f, new Transform( ghostPos, ghostRot ), overlay: true );
				DebugOverlay.Line( ghostPos + Vector3.Up * 36f, ghostPos + Vector3.Up * 36f + ghostRot.Forward * 26f, ghostCol, 0f, global::Transform.Zero, overlay: true );
				DebugOverlay.Text( ghostPos + Vector3.Up * (isLoot ? 24f : 78f), $"[F6] {selMeta.ShortLabel}", 11f, TextFlag.Center, ghostCol, 0f, overlay: true );
			}
		}
	}
	private void DrawBallisticsDebug( Vector3 camPos )
	{
		// 1. Live weapon muzzle marker & long barrel axis ray on all firearm-holding players
		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var ply = players[i];
			if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive || !ply.Weapons.IsValid() ) continue;
			if ( camPos.DistanceSquared( ply.WorldPosition ) > 2400f * 2400f ) continue;

			if ( !ply.Weapons.TryGetDebugMuzzle( out var muzzlePos, out var muzzleDir, out var bulletSrc, out bool wallClipped ) )
				continue;

			// Muzzle origin sphere & long aim ray traced to first hit (up to 8192u)
			const float maxAimRayLen = 8192f;
			var aimTr = Scene.Trace.Ray( bulletSrc, bulletSrc + muzzleDir * maxAimRayLen )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "effect", "trigger", "pickup", "localweapon" )
				.Run();
			var aimEnd = aimTr.Hit ? aimTr.HitPosition : (bulletSrc + muzzleDir * maxAimRayLen);
			var aimCol = wallClipped ? Color.Orange : Color.Cyan;

			DebugOverlay.Sphere( new Sphere( muzzlePos, 0.75f ), Color.Yellow, 0f, global::Transform.Zero, overlay: true );
			DebugOverlay.Line( bulletSrc, aimEnd, aimCol, 0f, global::Transform.Zero, overlay: true );
			if ( aimTr.Hit )
				DebugOverlay.Sphere( new Sphere( aimEnd, 1.1f ), aimCol, 0f, global::Transform.Zero, overlay: true );

			// Tiny orthogonal crosshair at exact muzzle point
			var right = Vector3.Cross( muzzleDir, Vector3.Up );
			if ( right.LengthSquared < 0.001f ) right = Vector3.Right;
			right = right.Normal;
			var up = Vector3.Cross( right, muzzleDir ).Normal;
			DebugOverlay.Line( muzzlePos - right * 1.6f, muzzlePos + right * 1.6f, Color.Yellow, 0f, global::Transform.Zero, overlay: true );
			DebugOverlay.Line( muzzlePos - up * 1.6f, muzzlePos + up * 1.6f, Color.Yellow, 0f, global::Transform.Zero, overlay: true );

			if ( wallClipped )
			{
				DebugOverlay.Sphere( new Sphere( bulletSrc, 0.65f ), Color.Red, 0f, global::Transform.Zero, overlay: true );
				DebugOverlay.Line( bulletSrc, muzzlePos, Color.Red, 0f, global::Transform.Zero, overlay: true );
				DebugOverlay.Text( bulletSrc + Vector3.Up * 2.0f, "BULLET SRC (CLIP)", 8f, TextFlag.Center, Color.Red, 0f, overlay: true );
			}
			else if ( camPos.DistanceSquared( muzzlePos ) < 450f * 450f )
			{
				DebugOverlay.Text( muzzlePos + Vector3.Up * 1.8f, "MUZZLE", 8f, TextFlag.Center, Color.Yellow, 0f, overlay: true );
			}
		}

		// 2. Persistent bullet flight trajectories, muzzle origins, penetrations, ricochets & organ hits
		float now = Time.Now;
		for ( int i = 0; i < _traceCount; i++ )
		{
			var e = _traces[i];
			float age = now - e.CreatedAt;
			if ( age < 0f || age > TraceLifetime ) continue;

			float alpha = Math.Clamp( 1f - age / TraceLifetime, 0.15f, 1f );
			Color lineCol = e.Kind switch
			{
				ZDebugTraceKind.Penetration => new Color( 1f, 0.55f, 0f, alpha ),
				ZDebugTraceKind.Ricochet => new Color( 1f, 0.15f, 1f, alpha ),
				ZDebugTraceKind.FleshHit => new Color( 1f, 0.12f, 0.12f, alpha ),
				ZDebugTraceKind.Melee => new Color( 1f, 0.85f, 0.2f, alpha ),
				ZDebugTraceKind.Shrapnel => new Color( 1f, 0.42f, 0.08f, alpha ),
				ZDebugTraceKind.Blast => new Color( 1f, 0.92f, 0.15f, alpha ),
				_ => new Color( 0.15f, 0.95f, 1f, alpha )
			};

			float endRadius = e.Kind switch
			{
				ZDebugTraceKind.FleshHit => 1.1f,
				ZDebugTraceKind.Shrapnel => 0.45f,
				ZDebugTraceKind.Blast => 1.0f,
				_ => 0.7f
			};
			DebugOverlay.Line( e.Start, e.End, lineCol, 0f, global::Transform.Zero, overlay: true );
			DebugOverlay.Sphere( new Sphere( e.End, endRadius ), lineCol, 0f, global::Transform.Zero, overlay: true );

			if ( e.ShowMuzzle )
			{
				var mCol = new Color( 1f, 0.95f, 0.1f, alpha );
				float originRad = e.Kind == ZDebugTraceKind.Blast ? 2.2f : 0.95f;
				string originTxt = e.Kind == ZDebugTraceKind.Blast ? "BLAST SRC" : "FIRE SRC";
				DebugOverlay.Sphere( new Sphere( e.MuzzleOrigin, originRad ), mCol, 0f, global::Transform.Zero, overlay: true );
				if ( camPos.DistanceSquared( e.MuzzleOrigin ) < 700f * 700f )
					DebugOverlay.Text( e.MuzzleOrigin + Vector3.Down * 2.2f, originTxt, 8f, TextFlag.Center, mCol, 0f, overlay: true );
			}

			if ( !string.IsNullOrEmpty( e.Label ) && camPos.DistanceSquared( e.End ) < 700f * 700f )
			{
				DebugOverlay.Text( e.End + Vector3.Up * 2.5f, e.Label, 9f, TextFlag.Center, lineCol, 0f, overlay: true );
			}
		}

		// 3. Rewound target ghost hitboxes (green wireframe + head sphere + live-to-rewound offset vector)
		for ( int i = 0; i < _ghostCount; i++ )
		{
			var g = _ghosts[i];
			float age = now - g.CreatedAt;
			if ( age < 0f || age > TraceLifetime ) continue;
			float alpha = Math.Clamp( 1f - age / TraceLifetime, 0.15f, 0.95f );
			var boxCol = new Color( 0.25f, 1f, 0.45f, alpha );
			var headCol = new Color( 1f, 0.92f, 0.2f, alpha );
			var linkCol = new Color( 0.4f, 0.95f, 1f, alpha * 0.7f );

			DebugOverlay.Box( new BBox( -g.HalfSize, g.HalfSize ), boxCol, 0f, new Transform( g.Center, g.Rot ), overlay: true );
			DebugOverlay.Sphere( new Sphere( g.HeadPos, g.HeadRadius ), headCol, 0f, global::Transform.Zero, overlay: true );
			if ( g.LivePos.DistanceSquared( g.Center ) > 1f )
				DebugOverlay.Line( g.LivePos, g.Center, linkCol, 0f, global::Transform.Zero, overlay: true );
			if ( camPos.DistanceSquared( g.HeadPos ) < 900f * 900f )
			{
				string txt = string.IsNullOrEmpty( g.Label )
					? $"REWIND {g.RewindMs:F0}ms"
					: $"REWIND {g.RewindMs:F0}ms {g.Label}";
				DebugOverlay.Text( g.HeadPos + Vector3.Up * (g.HeadRadius + 3f), txt, 9f, TextFlag.Center, boxCol, 0f, overlay: true );
			}
		}
	}

}

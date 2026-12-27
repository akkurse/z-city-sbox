namespace ZCity;

public struct ZBulletParams
{
	public Vector3 Origin;
	public Vector3 Direction;
	public float Damage;
	public float Force;
	public float Penetration;
	public float Diameter;
	public float SpeedMeters;
	public float Spread;
	public int Pellets;
	public float MaxDistance;
	public bool IsBuckshot;
	public bool IsRubber;
	public bool IsTranquilizer;
	public bool NoRicochet;
	public bool Suppressed;
	public GameObject Attacker;
	public string WeaponId;
	public ZPlayer ShooterPlayer;
	public bool IsExplosive;
	public bool IsIncendiary;
	public bool IsShrapnel;
	public float AirResistMul;
	public string AmmoType;
	public float MassGrams;
	public bool DontUsePhysBullets;
	public float ShockMul;
	public float PainMul;
	public float ClientViewTime;
	public ulong SkipWorldImpactSteamId;
}

/// <summary>
/// Faithful Z-City ballistics (sh_bullet.lua + sh_luabullets.lua + phys_bullets):
/// circular spread, surface_hardness wall penetration (5 hu march, material exit hole/spall, 0.65x dmg),
/// ricochet (0.85x dmg, preserved penetration, combined 6-hop cap), dead-band bulletdrop,
/// segment-clamped near-miss suppression + >5000 HU distant crack,
/// multiplayer-broadcast impact/ricochet SFX, and special ammo parity (rubber, tranquilizer, incendiary, explosive, flash-defense, blank, pulse, blood).
/// </summary>
public static partial class ZBallistics
{
	private enum HitOutcome
	{
		Stopped,
		Ricochet,
		Penetrate
	}

	public static void Fire( Scene scene, ZBulletParams p )
	{
		if ( !Networking.IsHost || !scene.IsValid() || p.Direction.LengthSquared < 0.0001f ) return;

		var def = !string.IsNullOrEmpty( p.WeaponId ) ? ZWeaponDatabase.Get( p.WeaponId ) : null;
		string activeAmmoName = !string.IsNullOrEmpty( p.AmmoType ) ? p.AmmoType : (def?.AmmoType ?? "");
		var ammo = !p.IsShrapnel && !string.IsNullOrEmpty( activeAmmoName )
			? ZAmmoDatabase.Get( activeAmmoName )
			: null;
		string ammoKey = (ammo?.Key ?? activeAmmoName ?? "").ToLowerInvariant().Replace( " ", "" );
		if ( string.IsNullOrEmpty( p.AmmoType ) && !string.IsNullOrEmpty( activeAmmoName ) )
			p.AmmoType = ammo?.Key ?? activeAmmoName;

		int pellets = Math.Clamp( p.Pellets, 1, 32 );
		float maxDist = p.MaxDistance > 0f ? p.MaxDistance : (ammo?.MaxDistance > 0f ? ammo.MaxDistance : 56756f);

		if ( p.SpeedMeters <= 0f && ammo?.SpeedMeters > 0f )
			p.SpeedMeters = ammo.SpeedMeters;
		if ( p.Diameter <= 0f && ammo?.DiameterMm > 0f )
			p.Diameter = ammo.DiameterMm;
		if ( p.MassGrams <= 0f )
			p.MassGrams = ammo?.MassGrams > 0f ? ammo.MassGrams : 8f;

		// Special ammo enrichment from sh_ammostuff.lua
		if ( p.IsTranquilizer || ammo?.IsTranquilizer == true || p.WeaponId == "weapon_tranquilizer" )
		{
			p.IsTranquilizer = true;
			p.Damage = MathF.Min( p.Damage > 0f ? p.Damage : 5f, 5f );
			p.Force = MathF.Min( p.Force > 0f ? p.Force : 10f, 10f );
			if ( p.SpeedMeters <= 0f ) p.SpeedMeters = 650f;
			p.Penetration = 0f;
			p.NoRicochet = true;
		}

		if ( p.IsRubber || ammo?.IsRubber == true || ammoKey is "23x75waver" or "12/70beanbag" or ".45rubber" or "18x45mmtraumatic" )
		{
			p.IsRubber = true;
			if ( ammoKey is "23x75waver" or "12/70beanbag" )
				p.NoRicochet = true;
		}

		// 9mm PAK Blank fires a 32 HU blank blast; 12/70 Blank is dry-fire-only IsBlank (sh_ammostuff.lua:957)
		bool isBlank = !p.IsShrapnel && ammoKey == "9mmpakblank";
		bool isFlashRound = !p.IsShrapnel && ammoKey is "9mmpakflashdefense" or "18x45mmflashdefense" or "23x75zvezda";
		bool isBloodRound = !p.IsShrapnel && ammoKey == "blood";

		if ( isBlank || isFlashRound )
		{
			maxDist = MathF.Min( maxDist, 32f );
			p.NoRicochet = true;
		}

		if ( ammoKey == "pulse" || ammo?.NoRicochet == true )
			p.NoRicochet = true;

		if ( ammoKey == "14.5x114mmbztm" )
			p.IsIncendiary = true;

		if ( ammo?.IsExplosive == true || p.WeaponId == "weapon_ags_30_handheld" )
			p.IsExplosive = true;

		if ( p.WeaponId == "weapon_zoraki" )
			p.DontUsePhysBullets = true;

		// Only multi-pellet loads behave as multi-pellet buckshot for spread/tracers; note Lua sh_ammostuff.lua comments out DMG_BUCKSHOT so pellets deal DMG_BULLET!
		bool isMultiBuckshot = p.IsBuckshot && pellets > 1;
		p.IsBuckshot = isMultiBuckshot;

		if ( p.ShockMul <= 0f )
			p.ShockMul = GetWeaponShockMultiplier( p.WeaponId );
		if ( p.PainMul <= 0f )
			p.PainMul = GetWeaponPainMultiplier( p.WeaponId );

		if ( p.AirResistMul <= 0f )
			p.AirResistMul = ammo?.AirResistMul > 0f ? ammo.AirResistMul : (isMultiBuckshot ? 0.0003f : 0.0001f);

		var baseDir = p.Direction.Normal;
		if ( !p.IsShrapnel && !isBlank )
			ZBotController.ReportSoundEvent( scene, p.Origin, p.Suppressed ? 340f : 1550f, p.Suppressed ? ZBotSoundKind.SuppressedShot : ZBotSoundKind.Gunshot, p.ShooterPlayer );
		if ( isFlashRound )
		{
			TriggerMuzzleFlashBlind( scene, p.Origin, baseDir, p.ShooterPlayer,
				ammoKey == "23x75zvezda" ? 700f : 500f,
				ammoKey == "23x75zvezda" ? 4.5f : 3.2f );
		}

		// Respect explicit per-weapon/ammo spread when > 0 (e.g. TOZ-106 0.018); only fall back to 0.032 when 0
		float effSpread = (isMultiBuckshot && p.Spread <= 0f) ? 0.032f : p.Spread;
		bool usePhys = !p.IsShrapnel && !isBlank && !isFlashRound && !p.DontUsePhysBullets
			&& (ZConVars.PhysBullets || p.IsExplosive || p.WeaponId is "weapon_ags_30_handheld" or "weapon_hg_crossbow" or "weapon_hg_bow");

		// Cap impact audio RPCs per multi-pellet volley so 25-pellet buckshot / 72-ray shrapnel stay network-lean
		int audioBudget = (pellets > 1 || p.IsShrapnel) ? 4 : 8;
		bool distantCrackSent = false;
		List<Vector3> tracerBatch = new( pellets * 4 );

		// Server-side analytical Lag Compensation v2:
		// Rewinds standing, crouching, leaning, AND faked ragdoll targets using exact RTT + client interpolation
		// (validated against HostSimTime clock) without ever mutating live Rubikon physics or proxy transforms.
		float rewindSec = ComputeRewindSeconds( p.ShooterPlayer, p.ClientViewTime );
		List<RewoundTarget> lagTargets = (!usePhys && rewindSec >= 0.005f)
			? BuildRewoundTargets( scene, p.ShooterPlayer, Time.Now - rewindSec, rewindSec )
			: null;

		for ( int i = 0; i < pellets; i++ )
		{
			var dir = ApplySpread( baseDir, effSpread );
			if ( usePhys )
				ZPhysBullet.Spawn( scene, p.Origin, dir, p, maxDist, isBloodRound, initialAdvanceSec: rewindSec );
			else
				TraceBulletRecursive( scene, p.Origin, dir, p.Damage, p.Force, p.Penetration, maxDist, p, 0, 0, null, isBlank || isFlashRound, isBloodRound, ref audioBudget, ref distantCrackSent, tracerBatch, lagTargets, rewindSec );
		}
		if ( tracerBatch.Count >= 2 )
		{
			ulong shooterSteamId = p.ShooterPlayer.IsValid() && !p.ShooterPlayer.IsBot
				? (ulong)(p.ShooterPlayer.Network.Owner?.SteamId ?? 0UL)
				: 0UL;
			ZGameManager.Current?.BroadcastTracers( tracerBatch, 25000f, 150f, shooterSteamId );
		}
	}

	// ---- Analytical 50Hz Server Lag Compensation v2 (standing, crouched, leaning & faked ragdolls) ----
	private const int LagCompMaxSamples = 40; // ~800ms at 50Hz
	private const float LagCompWindow = 0.70f;
	private const int LagBoneCount = 13; // 1:1 with ZOrganHitboxes.MaleGroups / FemaleGroups

	private sealed class LagCompSnapshot
	{
		public float Time;
		public Vector3 RootPos;
		public Rotation RootRot;
		public Angles EyeAngles;
		public float LeanAmount;
		public bool IsCrouching;
		public bool IsFaked;
		public bool IsFemale;
		public Vector3 HullMin;
		public Vector3 HullMax;
		public Vector3 SkullCenter;
		public Vector3 NeckCenter;
		public Vector3 HeadFwd;
		public Vector3 TorsoFwd;
		public readonly Transform[] Bones = new Transform[LagBoneCount];
		public readonly bool[] HasBone = new bool[LagBoneCount];
	}

	private sealed class RewoundTarget
	{
		public ZPlayer Player;
		public LagCompSnapshot Snap;
		public Vector3 LiveCenter;
		public GameObject RagdollGo;
	}

	private struct RewoundPlayerHit
	{
		public bool Hit;
		public RewoundTarget Target;
		public float Distance;
		public Vector3 HitPos;
		public Vector3 HitNormal;
		public string BoneName;
		public ZHitGroup HitGroup;
	}

	private static Scene _lagCompScene;
	private static float _nextLagCompPruneAt;
	private static readonly Dictionary<Guid, List<LagCompSnapshot>> _lagCompHistory = new();
	private static ZPlayer _activeRewoundVictim;
	private static LagCompSnapshot _activeRewoundSnap;

	internal static bool TryGetActiveRewoundBone( ZPlayer ply, int groupIndex, out Transform tx )
	{
		if ( _activeRewoundVictim is not null && ply == _activeRewoundVictim && _activeRewoundSnap is not null
			&& groupIndex >= 0 && groupIndex < LagBoneCount && _activeRewoundSnap.HasBone[groupIndex] )
		{
			tx = _activeRewoundSnap.Bones[groupIndex];
			return true;
		}
		tx = global::Transform.Zero;
		return false;
	}

	internal static bool TryGetActiveRewoundFacing( ZPlayer ply, out Vector3 headFwd, out Vector3 torsoFwd )
	{
		if ( _activeRewoundVictim is not null && ply == _activeRewoundVictim && _activeRewoundSnap is not null )
		{
			headFwd = _activeRewoundSnap.HeadFwd;
			torsoFwd = _activeRewoundSnap.TorsoFwd;
			return true;
		}
		headFwd = Vector3.Forward;
		torsoFwd = Vector3.Forward;
		return false;
	}

	internal static float ComputeRewindSeconds( ZPlayer shooter, float clientViewTime )
	{
		if ( !shooter.IsValid() || shooter.IsBot ) return 0f;
		if ( shooter.Network.Owner is not { } owner || owner == Connection.Host ) return 0f;

		float maxRewind = Math.Clamp( ZConVars.LagCompMax, 0.05f, 0.50f );
		float interpSec = Math.Clamp( ZConVars.LagCompInterp, 0f, 0.20f );
		float rttSec = Math.Clamp( owner.Ping * 0.001f, 0f, 0.50f );
		float expectedRewind = rttSec + interpSec;

		if ( clientViewTime > 0f && float.IsFinite( clientViewTime ) )
		{
			float claimedAge = Time.Now - clientViewTime;
			float minAllowed = MathF.Max( 0f, expectedRewind - 0.075f );
			float maxAllowed = expectedRewind + 0.095f;
			return Math.Clamp( Math.Clamp( claimedAge, minAllowed, maxAllowed ), 0f, maxRewind );
		}
		return Math.Clamp( expectedRewind, 0f, maxRewind );
	}

	private static Rotation MakeBasisRot( Vector3 xAxis, Vector3 yAxis, Vector3 zAxis )
	{
		var fwd = xAxis.LengthSquared > 1e-6f ? xAxis.Normal : Vector3.Forward;
		var up = zAxis.LengthSquared > 1e-6f ? zAxis.Normal : Vector3.Up;
		if ( MathF.Abs( Vector3.Dot( fwd, up ) ) > 0.995f )
			up = MathF.Abs( fwd.z ) > 0.9f ? Vector3.Right : Vector3.Up;
		return Rotation.LookAt( fwd, up );
	}

	private static LagCompSnapshot CapturePlayerSnapshot( ZPlayer ply, float now )
	{
		var snap = new LagCompSnapshot
		{
			Time = now,
			EyeAngles = ply.SyncedEyeAngles,
			IsFaked = ply.Fake?.IsFaked == true,
			IsFemale = ply.IsFemaleModel
		};
		snap.IsCrouching = !snap.IsFaked && ply.IsCrouching;
		snap.LeanAmount = snap.IsFaked ? 0f : ply.LeanAmount;

		Vector3 rootPos = snap.IsFaked && ply.Fake.IsValid() ? ply.Fake.GetPelvisPosition() : ply.WorldPosition;
		if ( !float.IsFinite( rootPos.x ) || !float.IsFinite( rootPos.y ) || !float.IsFinite( rootPos.z ) )
			rootPos = ply.WorldPosition;
		snap.RootPos = rootPos;
		snap.RootRot = ply.WorldRotation;

		var groups = ZOrganHitboxes.GetGroups( snap.IsFemale );
		int liveValveCount = 0;
		for ( int g = 0; g < LagBoneCount && g < groups.Length; g++ )
		{
			if ( ply.TryGetBoneWorld( groups[g].ValveBone, out var btx, out bool isValve ) && isValve && float.IsFinite( btx.Position.x ) )
			{
				snap.Bones[g] = btx.WithScale( 1f );
				snap.HasBone[g] = true;
				liveValveCount++;
			}
		}

		// Headless dedicated server fallback (or partial ragdoll): synthesize exact ValveBiped anatomical frames
		// aligned to ZOrganHitboxes bone axes so organs, headshots, crouch & lean stay 100% accurate without GPU SceneModel!
		if ( !snap.IsFaked && liveValveCount < LagBoneCount )
		{
			var yawRot = Rotation.FromYaw( snap.EyeAngles.yaw );
			var headRot = snap.EyeAngles.ToRotation();
			Vector3 fwd = yawRot.Forward;
			Vector3 right = yawRot.Right;
			Vector3 left = -right;
			Vector3 leanOff = right * (snap.LeanAmount * 11f);
			float leanTiltRad = -snap.LeanAmount * 0.16f;
			Vector3 torsoUp = (Vector3.Up * MathF.Cos( leanTiltRad ) + right * MathF.Sin( leanTiltRad )).Normal;
			Vector3 torsoLeft = Vector3.Cross( torsoUp, fwd ).Normal;
			if ( torsoLeft.LengthSquared < 0.01f ) torsoLeft = left;

			bool cr = snap.IsCrouching;
			Vector3 pelvisPos = rootPos + Vector3.Up * (cr ? 20f : 38f) + leanOff * 0.25f;
			Vector3 spinePos = pelvisPos + torsoUp * (cr ? 4.5f : 7.5f) + leanOff * 0.20f;
			Vector3 spine2Pos = pelvisPos + torsoUp * (cr ? 9.5f : 15.5f) + leanOff * 0.50f;
			Vector3 neckPos = rootPos + Vector3.Up * (cr ? 33.0f : 60.5f) + leanOff;
			Vector3 headPos = rootPos + Vector3.Up * (cr ? 36.2f : 64.5f) + leanOff;

			// Use human.vmdl BodyRenderer bone positions if alive & finite on dedicated server for even closer posture tracking
			if ( ply.BodyRenderer.IsValid() )
			{
				if ( ZBoneUtil.TryGetBoneTransform( ply.BodyRenderer, "head", out var hb ) && float.IsFinite( hb.Position.x ) && hb.Position.DistanceSquared( rootPos ) < 85f * 85f )
				{
					headPos = hb.Position + leanOff * 0.65f;
					neckPos = headPos - Vector3.Up * 4.2f;
				}
				if ( ZBoneUtil.TryGetBoneTransform( ply.BodyRenderer, "spine_2", out var sb2 ) && float.IsFinite( sb2.Position.x ) && sb2.Position.DistanceSquared( rootPos ) < 80f * 80f )
					spine2Pos = sb2.Position + leanOff * 0.45f;
				if ( ZBoneUtil.TryGetBoneTransform( ply.BodyRenderer, "pelvis", out var pb ) && float.IsFinite( pb.Position.x ) && pb.Position.DistanceSquared( rootPos ) < 60f * 60f )
					pelvisPos = pb.Position + leanOff * 0.15f;
			}

			// Exact ValveBiped bone axis frames matching ZOrganHitboxes.Host.cs:
			// Head1/Neck1: +X=headUp, -Y=headFwd, +Z=headRight
			// Spine2/Spine: +X=torsoUp, +Y=fwd, +Z=torsoLeft
			// Pelvis: +X=left, +Y=up, +Z=fwd
			Rotation headBoneRot = MakeBasisRot( headRot.Up, -headRot.Forward, headRot.Right );
			Rotation torsoBoneRot = MakeBasisRot( torsoUp, fwd, torsoLeft );
			Rotation pelvisBoneRot = MakeBasisRot( left, Vector3.Up, fwd );

			Vector3 lSh = spine2Pos + torsoUp * 5.5f + left * 7.2f;
			Vector3 rSh = spine2Pos + torsoUp * 5.5f + right * 7.2f;
			Vector3 lElb = lSh - torsoUp * 8.5f + fwd * 4.5f;
			Vector3 rElb = rSh - torsoUp * 8.5f + fwd * 4.5f;
			Vector3 lHand = lElb + fwd * 10.5f + right * 3.0f;
			Vector3 rHand = rElb + fwd * 10.5f + left * 2.5f;

			Vector3 lHip = pelvisPos + left * 4.2f - Vector3.Up * 2f;
			Vector3 rHip = pelvisPos + right * 4.2f - Vector3.Up * 2f;
			Vector3 lKnee = lHip - Vector3.Up * (cr ? 9f : 17.5f) + fwd * (cr ? 7.5f : 1.0f);
			Vector3 rKnee = rHip - Vector3.Up * (cr ? 9f : 17.5f) + fwd * (cr ? 7.5f : 1.0f);
			Vector3 lAnk = rootPos + left * 4.2f + Vector3.Up * 3f;
			Vector3 rAnk = rootPos + right * 4.2f + Vector3.Up * 3f;

			void Fill( int idx, Vector3 p, Rotation r )
			{
				if ( !snap.HasBone[idx] )
				{
					snap.Bones[idx] = new Transform( p, r, 1f );
					snap.HasBone[idx] = true;
				}
			}

			Fill( 0, headPos, headBoneRot );
			Fill( 1, neckPos, headBoneRot );
			Fill( 2, spine2Pos, torsoBoneRot );
			Fill( 3, spinePos, torsoBoneRot );
			Fill( 4, pelvisPos, pelvisBoneRot );
			Fill( 5, lSh, SafeLookAt( lElb - lSh ) );
			Fill( 6, rSh, SafeLookAt( rElb - rSh ) );
			Fill( 7, lElb, SafeLookAt( lHand - lElb ) );
			Fill( 8, rElb, SafeLookAt( rHand - rElb ) );
			Fill( 9, lHip, SafeLookAt( lKnee - lHip ) );
			Fill( 10, rHip, SafeLookAt( rKnee - rHip ) );
			Fill( 11, lKnee, SafeLookAt( lAnk - lKnee ) );
			Fill( 12, rKnee, SafeLookAt( rAnk - rKnee ) );
		}
		else if ( snap.IsFaked && liveValveCount == 0 && ply.Fake.IsValid() )
		{
			var htx = ply.Fake.GetHeadTransform();
			Vector3 hp = float.IsFinite( htx.Position.x ) ? htx.Position : (rootPos + Vector3.Up * 12f);
			snap.Bones[0] = new Transform( hp, htx.Rotation, 1f );
			snap.HasBone[0] = true;
			snap.Bones[4] = new Transform( rootPos, snap.RootRot, 1f );
			snap.HasBone[4] = true;
		}

		// Skull / Neck centers & facing vectors
		if ( snap.IsFaked )
		{
			if ( snap.HasBone[0] )
			{
				var h = snap.Bones[0];
				snap.SkullCenter = h.Position + h.Rotation.Forward * 3.0f;
				snap.NeckCenter = snap.HasBone[1] ? snap.Bones[1].Position : (h.Position - h.Rotation.Forward * 4.5f);
				snap.HeadFwd = h.Rotation.Right.LengthSquared > 0.01f ? h.Rotation.Right.Normal : snap.EyeAngles.ToRotation().Forward;
			}
			else
			{
				snap.SkullCenter = rootPos + Vector3.Up * 10f;
				snap.NeckCenter = rootPos + Vector3.Up * 6f;
				snap.HeadFwd = snap.EyeAngles.ToRotation().Forward;
			}
			snap.TorsoFwd = snap.HasBone[2] && snap.Bones[2].Rotation.Right.LengthSquared > 0.01f
				? snap.Bones[2].Rotation.Right.Normal
				: Rotation.FromYaw( snap.EyeAngles.yaw ).Forward;
		}
		else
		{
			Vector3 upAxis = Vector3.Up;
			if ( snap.HasBone[0] && snap.HasBone[1] )
			{
				var delta = snap.Bones[0].Position - snap.Bones[1].Position;
				if ( delta.LengthSquared > 0.25f ) upAxis = delta.Normal;
				snap.NeckCenter = snap.Bones[1].Position;
				snap.SkullCenter = snap.Bones[0].Position + upAxis * 3.2f;
			}
			else if ( snap.HasBone[0] )
			{
				snap.NeckCenter = snap.Bones[0].Position - Vector3.Up * 4.5f;
				snap.SkullCenter = snap.Bones[0].Position + Vector3.Up * 3.2f;
			}
			else
			{
				float standH = snap.IsCrouching ? 36f : 72f;
				snap.SkullCenter = rootPos + Vector3.Up * (standH - 5f);
				snap.NeckCenter = rootPos + Vector3.Up * (standH - 11f);
			}
			snap.HeadFwd = snap.EyeAngles.ToRotation().Forward;
			snap.TorsoFwd = Rotation.FromYaw( snap.EyeAngles.yaw ).Forward;
		}

		RecomputeSnapshotBounds( snap );
		return snap;
	}

	private static void RecomputeSnapshotBounds( LagCompSnapshot snap )
	{
		Vector3 min = snap.SkullCenter;
		Vector3 max = snap.SkullCenter;
		void Grow( Vector3 p, float pad )
		{
			if ( !float.IsFinite( p.x ) ) return;
			min = Vector3.Min( min, p - new Vector3( pad ) );
			max = Vector3.Max( max, p + new Vector3( pad ) );
		}
		Grow( snap.SkullCenter, 8f );
		Grow( snap.NeckCenter, 6f );
		if ( !snap.IsFaked )
		{
			Grow( snap.RootPos, 14f );
			Grow( snap.RootPos + Vector3.Up * (snap.IsCrouching ? 40f : 74f), 14f );
		}
		for ( int i = 0; i < LagBoneCount; i++ )
		{
			if ( snap.HasBone[i] )
			{
				Grow( snap.Bones[i].Position, 11f );
				if ( i is 7 or 8 ) Grow( snap.Bones[i].Position + snap.Bones[i].Rotation.Forward * 11f, 6f );
				else if ( i is 11 or 12 ) Grow( snap.Bones[i].Position + snap.Bones[i].Rotation.Forward * 15f, 6f );
			}
		}
		snap.HullMin = min;
		snap.HullMax = max;
	}

	public static void RecordLagCompSample( Scene scene )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;
		if ( _lagCompScene != scene )
		{
			_lagCompScene = scene;
			_lagCompHistory.Clear();
			_nextLagCompPruneAt = 0f;
		}
		float now = Time.Now;

		var players = ZPlayer.GetAllInScene( scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var ply = players[i];
			if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			var id = ply.GameObject.Id;
			if ( !_lagCompHistory.TryGetValue( id, out var list ) )
			{
				list = new List<LagCompSnapshot>( LagCompMaxSamples );
				_lagCompHistory[id] = list;
			}
			// Guard against duplicate recording in the same simulation timestamp
			if ( list.Count > 0 && now - list[list.Count - 1].Time < 0.008f )
				continue;

			list.Add( CapturePlayerSnapshot( ply, now ) );
			while ( list.Count > LagCompMaxSamples || (list.Count > 2 && now - list[0].Time > LagCompWindow) )
				list.RemoveAt( 0 );
		}

		// Periodically prune stale entries from dead/disconnected players
		if ( now >= _nextLagCompPruneAt && _lagCompHistory.Count > 0 )
		{
			_nextLagCompPruneAt = now + 2.0f;
			List<Guid> deadIds = null;
			foreach ( var kv in _lagCompHistory )
			{
				var l = kv.Value;
				if ( l.Count == 0 || now - l[l.Count - 1].Time > LagCompWindow + 0.5f )
				{
					deadIds ??= new List<Guid>( 4 );
					deadIds.Add( kv.Key );
				}
			}
			if ( deadIds is not null )
			{
				for ( int i = 0; i < deadIds.Count; i++ )
					_lagCompHistory.Remove( deadIds[i] );
			}
		}
	}

	private static LagCompSnapshot SampleSnapshot( List<LagCompSnapshot> list, float targetTime )
	{
		if ( list is null || list.Count == 0 ) return null;
		if ( targetTime <= list[0].Time ) return list[0];
		int last = list.Count - 1;
		if ( targetTime >= list[last].Time ) return list[last];

		for ( int i = last; i > 0; i-- )
		{
			var a = list[i - 1];
			var b = list[i];
			if ( targetTime >= a.Time && targetTime <= b.Time )
			{
				float span = b.Time - a.Time;
				float t = span > 0.0001f ? Math.Clamp( (targetTime - a.Time) / span, 0f, 1f ) : 1f;
				// Never interpolate across a teleport/respawn (>320u) or fake/unfake state transition
				if ( a.IsFaked != b.IsFaked || (a.RootPos - b.RootPos).LengthSquared > 320f * 320f )
					return t < 0.5f ? a : b;

				var interp = new LagCompSnapshot
				{
					Time = targetTime,
					RootPos = Vector3.Lerp( a.RootPos, b.RootPos, t ),
					RootRot = Rotation.Slerp( a.RootRot, b.RootRot, t ),
					EyeAngles = ZMath.SlerpAngles( a.EyeAngles, b.EyeAngles, t ),
					LeanAmount = MathX.Lerp( a.LeanAmount, b.LeanAmount, t ),
					IsCrouching = t < 0.5f ? a.IsCrouching : b.IsCrouching,
					IsFaked = a.IsFaked,
					IsFemale = a.IsFemale,
					SkullCenter = Vector3.Lerp( a.SkullCenter, b.SkullCenter, t ),
					NeckCenter = Vector3.Lerp( a.NeckCenter, b.NeckCenter, t ),
					HeadFwd = Vector3.Lerp( a.HeadFwd, b.HeadFwd, t ).Normal,
					TorsoFwd = Vector3.Lerp( a.TorsoFwd, b.TorsoFwd, t ).Normal
				};
				if ( interp.HeadFwd.LengthSquared < 0.01f ) interp.HeadFwd = b.HeadFwd;
				if ( interp.TorsoFwd.LengthSquared < 0.01f ) interp.TorsoFwd = b.TorsoFwd;

				for ( int k = 0; k < LagBoneCount; k++ )
				{
					if ( a.HasBone[k] && b.HasBone[k] )
					{
						interp.Bones[k] = new Transform(
							Vector3.Lerp( a.Bones[k].Position, b.Bones[k].Position, t ),
							Rotation.Slerp( a.Bones[k].Rotation, b.Bones[k].Rotation, t ),
							1f );
						interp.HasBone[k] = true;
					}
					else if ( b.HasBone[k] )
					{
						interp.Bones[k] = b.Bones[k];
						interp.HasBone[k] = true;
					}
					else if ( a.HasBone[k] )
					{
						interp.Bones[k] = a.Bones[k];
						interp.HasBone[k] = true;
					}
				}
				RecomputeSnapshotBounds( interp );
				return interp;
			}
		}
		return null;
	}

	private static List<RewoundTarget> BuildRewoundTargets( Scene scene, ZPlayer shooter, float targetTime, float rewindSec )
	{
		if ( !scene.IsValid() || rewindSec < 0.005f ) return null;
		var players = ZPlayer.GetAllInScene( scene );
		List<RewoundTarget> list = null;
		for ( int i = 0; i < players.Count; i++ )
		{
			var ply = players[i];
			if ( !ply.IsValid() || ply == shooter || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			if ( !_lagCompHistory.TryGetValue( ply.GameObject.Id, out var hist ) || hist.Count == 0 ) continue;
			var snap = SampleSnapshot( hist, targetTime );
			if ( snap is null ) continue;

			// Guard against teleport/respawn between targetTime and live now
			Vector3 livePos = (ply.Fake?.IsFaked == true && ply.Fake.IsValid()) ? ply.Fake.GetPelvisPosition() : ply.WorldPosition;
			if ( !float.IsFinite( livePos.x ) ) livePos = ply.WorldPosition;
			if ( (snap.RootPos - livePos).LengthSquared > 420f * 420f ) continue;

			list ??= new List<RewoundTarget>( 8 );
			Vector3 liveCenter = snap.IsFaked ? livePos : (livePos + Vector3.Up * (ply.IsCrouching ? 18f : 36f));
			list.Add( new RewoundTarget
			{
				Player = ply,
				Snap = snap,
				LiveCenter = liveCenter,
				RagdollGo = ply.Fake?.RagdollObject.IsValid() == true ? ply.Fake.RagdollObject : null
			} );
		}
		return list;
	}

	private static bool TryRayAABB( Vector3 ro, Vector3 rd, Vector3 bmin, Vector3 bmax, float maxDist )
	{
		float tMin = 0f;
		float tMax = maxDist;
		if ( !SlabRay( ro.x, rd.x, bmin.x, bmax.x, ref tMin, ref tMax ) ) return false;
		if ( !SlabRay( ro.y, rd.y, bmin.y, bmax.y, ref tMin, ref tMax ) ) return false;
		if ( !SlabRay( ro.z, rd.z, bmin.z, bmax.z, ref tMin, ref tMax ) ) return false;
		return tMax >= 0f && tMin <= maxDist;
	}

	private static bool SlabRay( float o, float d, float min, float max, ref float tMin, ref float tMax )
	{
		if ( MathF.Abs( d ) < 1e-6f )
			return o >= min && o <= max;
		float inv = 1f / d;
		float t1 = (min - o) * inv;
		float t2 = (max - o) * inv;
		if ( t1 > t2 ) (t1, t2) = (t2, t1);
		if ( t1 > tMin ) tMin = t1;
		if ( t2 < tMax ) tMax = t2;
		return tMin <= tMax;
	}

	private static bool TryRayCapsule( Vector3 ro, Vector3 rd, Vector3 a, Vector3 b, float radius, float maxDist, out float tHit, out Vector3 hitNormal )
	{
		tHit = 0f;
		hitNormal = -rd;
		var ba = b - a;
		float baba = Vector3.Dot( ba, ba );
		if ( baba < 0.0004f )
		{
			if ( !TryRaySphere( ro, rd, a, radius, out float ts ) || ts > maxDist ) return false;
			tHit = ts;
			var hp = ro + rd * ts;
			var n = hp - a;
			hitNormal = n.LengthSquared > 1e-6f ? n.Normal : -rd;
			return true;
		}

		var oa = ro - a;
		float bard = Vector3.Dot( ba, rd );
		float baoa = Vector3.Dot( ba, oa );
		float rdoa = Vector3.Dot( rd, oa );
		float oaoa = Vector3.Dot( oa, oa );

		float k2 = baba - bard * bard;
		float k1 = baba * rdoa - baoa * bard;
		float k0 = baba * oaoa - baoa * baoa - radius * radius * baba;
		float h = k1 * k1 - k2 * k0;
		if ( h < 0f ) return false;

		if ( k2 > 1e-6f )
		{
			float s = MathF.Sqrt( h );
			float t = (-k1 - s) / k2;
			if ( t < 0f )
			{
				// Check if ray starts inside the capsule
				float tExit = (-k1 + s) / k2;
				if ( tExit < 0f ) return false;
				t = 0f;
			}
			float y = baoa + t * bard;
			if ( y >= 0f && y <= baba )
			{
				if ( t > maxDist ) return false;
				tHit = t;
				var p = ro + rd * t;
				var closest = a + ba * (y / baba);
				var n = p - closest;
				hitNormal = n.LengthSquared > 1e-6f ? n.Normal : -rd;
				return true;
			}
		}

		// Check end-cap spheres
		bool hitA = TryRaySphere( ro, rd, a, radius, out float tA ) && tA <= maxDist;
		bool hitB = TryRaySphere( ro, rd, b, radius, out float tB ) && tB <= maxDist;
		if ( !hitA && !hitB ) return false;
		if ( hitA && (!hitB || tA <= tB) )
		{
			tHit = tA;
			var n = (ro + rd * tA) - a;
			hitNormal = n.LengthSquared > 1e-6f ? n.Normal : -rd;
			return true;
		}
		tHit = tB;
		var nb = (ro + rd * tB) - b;
		hitNormal = nb.LengthSquared > 1e-6f ? nb.Normal : -rd;
		return true;
	}

	private static bool TryTraceLagCompTargets(
		List<RewoundTarget> targets, Vector3 ro, Vector3 rd, float maxDist,
		ZPlayer shooter, int ricCount, GameObject extraIgnore, out RewoundPlayerHit best )
	{
		best = default;
		if ( targets is null || targets.Count == 0 ) return false;

		float bestT = maxDist;
		for ( int ti = 0; ti < targets.Count; ti++ )
		{
			var tgt = targets[ti];
			var ply = tgt.Player;
			if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			if ( ricCount == 0 && ply == shooter ) continue;
			if ( extraIgnore.IsValid() && (ply.GameObject == extraIgnore || tgt.RagdollGo == extraIgnore) ) continue;

			var snap = tgt.Snap;
			if ( !TryRayAABB( ro, rd, snap.HullMin, snap.HullMax, bestT ) ) continue;

			var org = ply.Organism;
			float hitT = bestT;
			Vector3 hitN = -rd;
			string hitBone = "";
			ZHitGroup hitHg = ZHitGroup.Generic;

			void TestSphere( Vector3 c, float r, string bName, ZHitGroup hg )
			{
				if ( ZOrganHitboxes.IsRegionAmputated( org, hg ) ) return;
				if ( TryRaySphere( ro, rd, c, r, out float ts ) && ts < hitT )
				{
					hitT = ts;
					var n = (ro + rd * ts) - c;
					hitN = n.LengthSquared > 1e-6f ? n.Normal : -rd;
					hitBone = bName;
					hitHg = hg;
				}
			}

			void TestCap( Vector3 a, Vector3 b, float r, string bName, ZHitGroup hg )
			{
				if ( ZOrganHitboxes.IsRegionAmputated( org, hg ) ) return;
				if ( TryRayCapsule( ro, rd, a, b, r, hitT, out float tc, out var nc ) && tc < hitT )
				{
					hitT = tc;
					hitN = nc;
					hitBone = bName;
					hitHg = hg;
				}
			}

			// 1. Head & Neck
			TestSphere( snap.SkullCenter, 6.2f, "ValveBiped.Bip01_Head1", ZHitGroup.Head );
			TestSphere( snap.NeckCenter, 4.3f, "ValveBiped.Bip01_Neck1", ZHitGroup.Neck );

			// 2. Torso (Chest, Stomach, Pelvis)
			if ( snap.HasBone[2] && snap.HasBone[1] )
				TestCap( snap.Bones[2].Position, snap.Bones[1].Position, 7.8f, "ValveBiped.Bip01_Spine2", ZHitGroup.Chest );
			else if ( snap.HasBone[2] )
				TestSphere( snap.Bones[2].Position, 8.2f, "ValveBiped.Bip01_Spine2", ZHitGroup.Chest );

			if ( snap.HasBone[4] && snap.HasBone[2] )
				TestCap( snap.Bones[4].Position, snap.Bones[2].Position, 7.4f, "ValveBiped.Bip01_Spine", ZHitGroup.Stomach );
			else if ( snap.HasBone[3] )
				TestSphere( snap.Bones[3].Position, 7.6f, "ValveBiped.Bip01_Spine", ZHitGroup.Stomach );

			if ( snap.HasBone[4] )
				TestSphere( snap.Bones[4].Position, 7.4f, "ValveBiped.Bip01_Pelvis", ZHitGroup.Pelvis );

			// 3. Arms
			if ( snap.HasBone[5] && snap.HasBone[7] )
				TestCap( snap.Bones[5].Position, snap.Bones[7].Position, 4.5f, "ValveBiped.Bip01_L_UpperArm", ZHitGroup.LeftArm );
			if ( snap.HasBone[6] && snap.HasBone[8] )
				TestCap( snap.Bones[6].Position, snap.Bones[8].Position, 4.5f, "ValveBiped.Bip01_R_UpperArm", ZHitGroup.RightArm );
			if ( snap.HasBone[7] )
				TestCap( snap.Bones[7].Position, snap.Bones[7].Position + snap.Bones[7].Rotation.Forward * 11f, 4.0f, "ValveBiped.Bip01_L_Forearm", ZHitGroup.LeftArm );
			if ( snap.HasBone[8] )
				TestCap( snap.Bones[8].Position, snap.Bones[8].Position + snap.Bones[8].Rotation.Forward * 11f, 4.0f, "ValveBiped.Bip01_R_Forearm", ZHitGroup.RightArm );

			// 4. Legs
			if ( snap.HasBone[9] && snap.HasBone[11] )
				TestCap( snap.Bones[9].Position, snap.Bones[11].Position, 5.8f, "ValveBiped.Bip01_L_Thigh", ZHitGroup.LeftLeg );
			if ( snap.HasBone[10] && snap.HasBone[12] )
				TestCap( snap.Bones[10].Position, snap.Bones[12].Position, 5.8f, "ValveBiped.Bip01_R_Thigh", ZHitGroup.RightLeg );
			if ( snap.HasBone[11] )
				TestCap( snap.Bones[11].Position, snap.Bones[11].Position + snap.Bones[11].Rotation.Forward * 15f, 4.6f, "ValveBiped.Bip01_L_Calf", ZHitGroup.LeftLeg );
			if ( snap.HasBone[12] )
				TestCap( snap.Bones[12].Position, snap.Bones[12].Position + snap.Bones[12].Rotation.Forward * 15f, 4.6f, "ValveBiped.Bip01_R_Calf", ZHitGroup.RightLeg );

			// 5. Fallback outer standing capsule when bones were completely unavailable
			if ( hitHg == ZHitGroup.Generic && !snap.IsFaked )
			{
				float h = snap.IsCrouching ? 36f : 72f;
				Vector3 bot = snap.RootPos + Vector3.Up * 10f;
				Vector3 top = snap.RootPos + Vector3.Up * MathF.Max( h - 10f, 14f );
				if ( TryRayCapsule( ro, rd, bot, top, 10.5f, hitT, out float tCap, out var nCap ) && tCap < hitT )
				{
					hitT = tCap;
					hitN = nCap;
					float fracZ = ((ro.z + rd.z * tCap) - snap.RootPos.z) / h;
					hitHg = fracZ > 0.76f ? ZHitGroup.Head : fracZ > 0.48f ? ZHitGroup.Chest : fracZ > 0.32f ? ZHitGroup.Stomach : ZHitGroup.LeftLeg;
					hitBone = hitHg == ZHitGroup.Head ? "ValveBiped.Bip01_Head1" : "ValveBiped.Bip01_Spine2";
				}
			}

			if ( hitHg != ZHitGroup.Generic && hitT < bestT )
			{
				bestT = hitT;
				best = new RewoundPlayerHit
				{
					Hit = true,
					Target = tgt,
					Distance = hitT,
					HitPos = ro + rd * hitT,
					HitNormal = hitN,
					BoneName = hitBone,
					HitGroup = hitHg
				};
			}
		}
		return best.Hit;
	}

	private static void EmitLagCompDebugGhost( Scene scene, RewoundPlayerHit hit, float rewindSec )
	{
		if ( !hit.Hit || hit.Target?.Snap is not { } snap ) return;
		Vector3 center = (snap.HullMin + snap.HullMax) * 0.5f;
		Vector3 half = (snap.HullMax - snap.HullMin) * 0.5f;
		half = new Vector3( Math.Clamp( half.x, 8f, 36f ), Math.Clamp( half.y, 8f, 36f ), Math.Clamp( half.z, 8f, 44f ) );
		Rotation rot = snap.IsFaked ? Rotation.Identity : Rotation.FromYaw( snap.EyeAngles.yaw );
		ZHostDebugOverlay.EmitHostLagCompGhost( scene, center, half, rot, snap.SkullCenter, 6.2f, hit.Target.LiveCenter, rewindSec * 1000f, $"[{hit.HitGroup.ToString().ToUpper()}]" );
	}

	/// <summary>Exact Lua SWEP.ShockMultiplier table (including base-weapon inheritance from weapon_m4super/weapon_ar15/weapon_akm/weapon_revolver2).</summary>
	internal static float GetWeaponShockMultiplier( string weaponId ) => weaponId switch
	{
		"weapon_musket" => 5.0f,
		"weapon_ar15" or "weapon_m4a1" or "weapon_ar_pistol" or "weapon_hk416" or "weapon_m249" or "weapon_sg552" or "weapon_asval"
			or "weapon_m4super" or "weapon_m590a1" or "weapon_remington870" or "weapon_remington870_roullet" or "weapon_spas12"
			or "weapon_xm1014" or "weapon_ks23" or "weapon_kar98" or "weapon_mosin" or "weapon_revolver2" or "weapon_revolver357"
			or "weapon_tranquilizer" => 3.0f,
		"weapon_akm" or "weapon_ak203" or "weapon_akmwreked" or "weapon_draco" or "weapon_vpo136" or "weapon_dracovska"
			or "weapon_sks" or "weapon_sr25" or "weapon_svd" or "weapon_hk21" or "weapon_m60" or "weapon_pkm"
			or "weapon_deagle" or "weapon_mp7" or "weapon_mp-80" or "weapon_osapb" or "weapon_zoraki"
			or "weapon_toz106" or "weapon_flintlock" or "weapon_ags_30_handheld" => 2.0f,
		"weapon_sok94" or "weapon_vpo209" or "weapon_winchester" => 1.5f,
		"weapon_p22" or "weapon_slugcat" => 0.8f,
		_ => 1.0f
	};

	/// <summary>Exact Lua SWEP.PainMultiplier table for firearms (weapon_winchester = 2.0).</summary>
	internal static float GetWeaponPainMultiplier( string weaponId ) => weaponId == "weapon_winchester" ? 2.0f : 1.0f;

	/// <summary>Exact sh_ammostuff.lua ammo-type `force` table used by sh_luabullets.lua:419 (flAmmoForce * flForce).</summary>
	internal static float GetAmmoBaseForce( string ammoType, bool isShrapnel )
	{
		if ( isShrapnel ) return 350f;
		var resolved = !string.IsNullOrEmpty( ammoType ) ? ZAmmoDatabase.Get( ammoType ) : null;
		string k = (resolved?.Key ?? ammoType ?? "").ToLowerInvariant().Replace( " ", "" );
		return k switch
		{
			"12.7x108mm" => 550f,
			"23x75sh10" or "23x75sh25" or "23x75barricade" or "23x75waver" => 450f,
			".338lapuamagnum" or "20/70slug" => 400f,
			"20/70gauge" => 370f,
			"12/70gauge" or "12/70blank" or "23x75zvezda" or "20/70flechette" or "metal_debris" or "metaldebris" or "shrapnel" => 350f,
			"7.62x51mm" or "7.62x51mmm993" or "7.62x54mm" or "7.62x54mm7n26" or "12/70slug" or "12/70rip" => 250f,
			"20mm" => 230f,
			"12.7x55mm" => 180f,
			"7.62x39mm" or "7.62x39mmbp" or "7.62x39mmbpgzh" or ".366tkm" or ".366tkmfmj" or ".366tkm'geksa'" or ".366tkmgeksa" => 160f,
			"9x39mm" or "9x39mmsp-6" or "9x39mmsp6" or ".50actionexpress" or ".50actionexpresscopper" or ".50actionexpresscoppersolid" or ".50actionexpressjhp" or "armature" or "grenade30x29mm" or "grenade_30x29mm" => 150f,
			".357magnum" => 130f,
			"7.62x39mmsp" => 127f,
			"7.62x25mm" or "pulse" or "blood" => 120f,
			".40sw" or ".38special" => 110f,
			"7.65x17mm" => 95f,
			"9x18mm" or "9x18mmpbm" or "9x17mm" => 90f,
			".22longrifle" => 70f,
			"tranquilizerdarts" or "tranq" => 50f,
			"arrow" => 5f,
			_ => 100f
		};
	}

	/// <summary>Exact sh_luabullets.lua circular Gaussian-biased disk spread with safe vertical basis.</summary>
	internal static Vector3 ApplySpread( Vector3 dir, float spread )
	{
		if ( spread <= 0.0001f || dir.LengthSquared < 0.000001f ) return dir.Normal;
		var n = dir.Normal;
		var rot = SafeLookAt( n );
		float rx = 0f, ry = 0f;
		for ( int tries = 0; tries < 8; tries++ )
		{
			rx = Game.Random.Float( -0.5f, 0.5f ) + Game.Random.Float( -0.5f, 0.5f );
			ry = Game.Random.Float( -0.5f, 0.5f ) + Game.Random.Float( -0.5f, 0.5f );
			if ( rx * rx + ry * ry <= 1f ) break;
		}
		return (n + rot.Right * (rx * spread) + rot.Up * (ry * spread)).Normal;
	}

	private static void BroadcastImpactSound( Scene scene, Vector3 pos, string soundId, float vol, float pitch, ref int audioBudget )
	{
		if ( audioBudget <= 0 ) return;
		audioBudget--;
		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastSound3DRpc( pos, soundId, vol, pitch );
	}

	private static void BroadcastImpactPool( Scene scene, Vector3 pos, string poolKey, float vol, float pitch, float dist, ref int audioBudget )
	{
		if ( audioBudget <= 0 ) return;
		audioBudget--;
		ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastMountedPoolRpc( pos, poolKey, vol, pitch, dist );
	}

	private static void TriggerMuzzleFlashBlind( Scene scene, Vector3 muzzlePos, Vector3 fireDir, ZPlayer shooter, float range, float maxBlind )
	{
		var hub = ZBallisticsAudioHub.GetOrCreate( scene );
		hub?.BroadcastFlashbangAudioRpc( muzzlePos );
		hub?.BroadcastExplosionVfxRpc( muzzlePos + fireDir * 10f, fireDir, 150f, false, false, true );
		ZGameManager.Current?.BroadcastScreenShake( muzzlePos, 12f, 80f, 0.5f, range * 0.7f );

		var flashPlayers = ZPlayer.GetAllInScene( scene );
		for ( int pi = 0; pi < flashPlayers.Count; pi++ )
		{
			var ply = flashPlayers[pi];
			if ( !ply.IsValid() || ply == shooter || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) continue;
			var eye = ply.GetEyeTransform();
			float dist = eye.Position.Distance( muzzlePos );
			if ( dist > range || dist < 1f ) continue;

			// Exact weapon_ks23.lua:374 & weapon_zoraki.lua:196: target must be facing the muzzle flash
			float dot = Vector3.Dot( eye.Forward, fireDir );
			float lookAtMuzzle = Vector3.Dot( eye.Forward, (muzzlePos - eye.Position).Normal );
			if ( dot > -0.5f && lookAtMuzzle < 0.5f ) continue;

			var tr = scene.Trace.Ray( muzzlePos, eye.Position )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( tr.Hit ) continue;

			float frac = 1f - Math.Clamp( dist / range, 0f, 1f );
			ply.Organism.ApplyTinnitus( 2.2f * frac + 0.6f );
			ply.Organism.FlashBlindUntil = MathF.Max( ply.Organism.FlashBlindUntil, Time.Now + maxBlind * frac + 1.2f );
			ply.Organism.Disorientation = MathF.Min( ply.Organism.Disorientation + 3.5f * frac, 10f );
		}
	}

	private static void TraceBulletRecursive(
		Scene scene, Vector3 start, Vector3 dir, float dmg, float force, float pen, float distLeft,
		ZBulletParams p, int penCount, int ricCount, GameObject extraIgnore, bool isBlankOrFlash, bool isBlood,
		ref int audioBudget, ref bool distantCrackSent, List<Vector3> tracerBatch,
		List<RewoundTarget> lagTargets = null, float rewindSec = 0f )
	{
		// Exact sh_bullet.lua:59-60: combined pen + ricochet hop budget capped at 6
		if ( distLeft <= 2f || (dmg <= 0.5f && !isBlood) || (penCount + ricCount) > 6 ) return;

		var trace = scene.Trace.Ray( start, start + dir * distLeft )
			.UseHitboxes( true )
			.WithoutTags( "effect", "trigger", "pickup", "projectile" );

		// On ricCount == 0 ignore shooter; ricocheted rounds CAN bounce back and hit the shooter!
		if ( ricCount == 0 && p.ShooterPlayer.IsValid() )
		{
			trace = trace.IgnoreGameObjectHierarchy( p.ShooterPlayer.GameObject );
			if ( p.ShooterPlayer.Fake.IsValid() && p.ShooterPlayer.Fake.RagdollObject.IsValid() )
				trace = trace.IgnoreGameObjectHierarchy( p.ShooterPlayer.Fake.RagdollObject );
		}
		if ( extraIgnore.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( extraIgnore );

		// Exclude rewound players' LIVE colliders so we test them strictly at their rewound snapshot poses
		if ( lagTargets is { Count: > 0 } )
		{
			for ( int li = 0; li < lagTargets.Count; li++ )
			{
				var lt = lagTargets[li];
				if ( lt.Player.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( lt.Player.GameObject );
				if ( lt.RagdollGo.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( lt.RagdollGo );
			}
		}

		var tr = trace.Run();
		float maxPlayerDist = tr.Hit ? tr.Distance : distLeft;
		RewoundPlayerHit rwHit = default;
		bool hitRewound = lagTargets is { Count: > 0 }
			&& TryTraceLagCompTargets( lagTargets, start, dir, maxPlayerDist, p.ShooterPlayer, ricCount, extraIgnore, out rwHit );
		var endPos = hitRewound ? rwHit.HitPos : (tr.Hit ? tr.HitPosition : tr.EndPosition);

		// Water surface bullet splash (sh_luabullets.lua:294-330)
		if ( !isBlankOrFlash && !p.IsTranquilizer )
			CheckWaterSplash( scene, start, endPos );

		// Near-miss suppression & >5000 HU distant crack (primary segment only; skipped for shrapnel/blank/rubber/tranq)
		if ( penCount == 0 && ricCount == 0 && !p.IsRubber && !p.IsTranquilizer && !p.IsShrapnel && !isBlankOrFlash )
			CheckSuppression( scene, start, endPos, p, null, ref distantCrackSent );

		// Broadcast tracer visual (always show on ricochet/penetration per sh_bullet.lua:206,258)
		if ( !isBlankOrFlash && !p.IsTranquilizer )
		{
			float tracerChance = (ricCount > 0 || penCount > 0) ? 1f : p.IsShrapnel ? 0.18f : p.IsBuckshot ? 0.25f : 0.65f;
			if ( tracerChance >= 1f || Game.Random.Float() < tracerChance )
			{
				if ( tracerBatch is not null )
				{
					tracerBatch.Add( start );
					tracerBatch.Add( endPos );
				}
				else
					ZGameManager.Current?.BroadcastTracer( start, endPos );
			}
		}

		if ( hitRewound )
		{
			var rwOutcome = ResolveRewoundPlayerHit(
				scene, rwHit, start, dir, dmg, force, pen, p, penCount, ricCount, isBlood, isBlankOrFlash,
				isPhysBullet: false, physSpeedLen: 0f, physStartLen: 0f, rewindSec: rewindSec,
				ref audioBudget,
				out var rwNextPos, out var rwNextDir, out float rwNextDmg, out float rwNextForce, out float rwNextPen,
				out float rwConsumedDist, out var rwNextExtraIgnore, out _, out var rwDebugLabel );

			string rwLbl = p.IsShrapnel
				? (string.IsNullOrEmpty( rwDebugLabel ) ? "SHRAP" : $"SHRAP {rwDebugLabel}")
				: rwDebugLabel;
			ZHostDebugOverlay.EmitHostBulletTrace( scene, start, endPos, p.Origin, ZDebugTraceKind.FleshHit, rwLbl, !p.IsShrapnel && penCount == 0 && ricCount == 0 );

			if ( rwOutcome == HitOutcome.Penetrate )
				TraceBulletRecursive( scene, rwNextPos, rwNextDir, rwNextDmg, rwNextForce, rwNextPen, distLeft - rwHit.Distance - rwConsumedDist, p, penCount + 1, ricCount, rwNextExtraIgnore, isBlankOrFlash, isBlood, ref audioBudget, ref distantCrackSent, tracerBatch, lagTargets, rewindSec );
			return;
		}

		if ( !tr.Hit )
		{
			var missKind = ricCount > 0 ? ZDebugTraceKind.Ricochet : penCount > 0 ? ZDebugTraceKind.Penetration : (p.IsShrapnel ? ZDebugTraceKind.Shrapnel : ZDebugTraceKind.Primary);
			ZHostDebugOverlay.EmitHostBulletTrace( scene, start, endPos, p.Origin, missKind, "", !p.IsShrapnel && penCount == 0 && ricCount == 0 );
			return;
		}
		if ( tr.StartedSolid )
		{
			var solidPly = tr.GameObject?.GetComponentInParent<ZPlayer>();
			var solidBridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			var solidVictim = solidPly ?? solidBridge?.OwnerPlayer;
			if ( !solidVictim.IsValid() || (solidVictim == p.ShooterPlayer && ricCount == 0) )
				return;
		}

		var outcome = ResolveImpact(
			scene, tr, start, dir, dmg, force, pen, p, penCount, ricCount, isBlood, isBlankOrFlash,
			isPhysBullet: false, physSpeedLen: 0f, physStartLen: 0f, physAirResist: 0f, physMassGrams: p.MassGrams,
			ref audioBudget,
			out var nextPos, out var nextDir, out float nextDmg, out float nextForce, out float nextPen,
			out float consumedDist, out var nextExtraIgnore, out _, out var debugHitLabel, out bool hitFlesh );

		{
			var segKind = hitFlesh
				? ZDebugTraceKind.FleshHit
				: ricCount > 0
					? ZDebugTraceKind.Ricochet
					: penCount > 0
						? ZDebugTraceKind.Penetration
						: (p.IsShrapnel ? ZDebugTraceKind.Shrapnel : ZDebugTraceKind.Primary);
			string lbl = debugHitLabel;
			if ( string.IsNullOrEmpty( lbl ) )
			{
				lbl = outcome == HitOutcome.Ricochet ? "RICOCHET" : outcome == HitOutcome.Penetrate ? "WALL PEN" : "";
			}
			else if ( p.IsShrapnel )
			{
				lbl = $"SHRAP {lbl}";
			}
			ZHostDebugOverlay.EmitHostBulletTrace( scene, start, endPos, p.Origin, segKind, lbl, !p.IsShrapnel && penCount == 0 && ricCount == 0 );
		}

		if ( outcome == HitOutcome.Ricochet )
		{
			TraceBulletRecursive( scene, nextPos, nextDir, nextDmg, nextForce, nextPen, distLeft - tr.Distance, p, penCount, ricCount + 1, null, isBlankOrFlash, isBlood, ref audioBudget, ref distantCrackSent, tracerBatch, lagTargets, rewindSec );
		}
		else if ( outcome == HitOutcome.Penetrate )
		{
			TraceBulletRecursive( scene, nextPos, nextDir, nextDmg, nextForce, nextPen, distLeft - tr.Distance - consumedDist, p, penCount + 1, ricCount, nextExtraIgnore, isBlankOrFlash, isBlood, ref audioBudget, ref distantCrackSent, tracerBatch, lagTargets, rewindSec );
		}
	}

	private static HitOutcome ResolveRewoundPlayerHit(
		Scene scene, RewoundPlayerHit rwHit, Vector3 segStart, Vector3 dir, float dmg, float force, float pen,
		ZBulletParams p, int penCount, int ricCount, bool isBlood, bool isBlankOrFlash,
		bool isPhysBullet, float physSpeedLen, float physStartLen, float rewindSec,
		ref int audioBudget,
		out Vector3 nextPos, out Vector3 nextDir, out float nextDmg, out float nextForce, out float nextPen,
		out float consumedDist, out GameObject nextExtraIgnore, out float physOutSpeedLen,
		out string debugHitLabel )
	{
		nextPos = rwHit.HitPos;
		nextDir = dir;
		nextDmg = dmg;
		nextForce = force;
		nextPen = pen;
		consumedDist = 0f;
		nextExtraIgnore = null;
		physOutSpeedLen = physSpeedLen;
		debugHitLabel = "";

		var victim = rwHit.Target.Player;
		var snap = rwHit.Target.Snap;
		int hopCount = penCount + ricCount;
		float physSpeedMul = isPhysBullet && physStartLen > 1f ? Math.Clamp( physSpeedLen / physStartLen, 0.05f, 1.2f ) : 1f;
		float impactDmg = isPhysBullet ? (dmg * MathF.Sqrt( physSpeedMul )) : dmg;
		float ammoBaseForce = GetAmmoBaseForce( p.AmmoType, p.IsShrapnel );

		if ( p.IsExplosive )
		{
			ZBlastUtil.Detonate(
				scene, rwHit.HitPos + rwHit.HitNormal * 4f,
				radius: 100f, damage: 50f, shrapnelCount: 600,
				attacker: p.Attacker, weaponId: p.WeaponId,
				ignite: false, shrapnelDmg: 40f, shrapnelPen: 8f, shrapnelMaxDist: 567f,
				concussionRadiusOverride: 250f, shrapnelForce: 4f );
			return HitOutcome.Stopped;
		}

		EmitLagCompDebugGhost( scene, rwHit, rewindSec );

		_activeRewoundVictim = victim;
		_activeRewoundSnap = snap;
		try
		{
			if ( isBlood )
			{
				if ( victim.Organism.IsValid() && victim.Organism.Alive )
				{
					victim.Organism.PainAdd = MathF.Min( victim.Organism.PainAdd + 60f, 150f );
					victim.Organism.Disorientation = MathF.Min( victim.Organism.Disorientation + 5f, 10f );
				}
				ZGameManager.Current?.BroadcastBloodImpact( rwHit.HitPos - dir * 3f, rwHit.HitNormal, dir, 48f );
				BroadcastImpactSound( scene, rwHit.HitPos, ZSounds.ImpactFlesh, 0.8f, 1f, ref audioBudget );
				return HitOutcome.Stopped;
			}

			string bone = rwHit.BoneName;
			ZHitGroup hg = rwHit.HitGroup;
			Vector3 impactPos = rwHit.HitPos;

			bool armorWillStop = WouldArmorStop( victim, hg, dir, pen, impactPos );
			float effShockMul = p.ShockMul > 0f ? p.ShockMul : GetWeaponShockMultiplier( p.WeaponId );
			float effPainMul = p.PainMul > 0f ? p.PainMul : GetWeaponPainMultiplier( p.WeaponId );
			float hitForceMag = force * ammoBaseForce * physSpeedMul;

			if ( p.IsTranquilizer )
			{
				if ( armorWillStop )
				{
					BroadcastImpactSound( scene, impactPos, ZSounds.ImpactMetal, 0.55f, 1.35f, ref audioBudget );
					ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastSparkBurstRpc( impactPos, SafeLookAt( rwHit.HitNormal ), 0.45f, false, 0.45f );
					return HitOutcome.Stopped;
				}
				victim.Organism?.ApplyDamage( new ZDamageRequest
				{
					Amount = MathF.Min( impactDmg, 5f ),
					Type = ZDamageType.Club,
					Position = impactPos,
					Origin = segStart,
					Direction = dir,
					Force = dir * hitForceMag,
					BoneName = bone,
					HitGroup = hg,
					Attacker = p.Attacker,
					WeaponId = p.WeaponId,
					Penetration = 0f,
					Diameter = p.Diameter,
					ShockMul = effShockMul,
					PainMul = effPainMul,
					IsRubber = true,
					IsTranquilizer = true
				} );
				BroadcastImpactSound( scene, impactPos, ZSounds.MeleeFlesh, 0.55f, 1.2f, ref audioBudget );
				return HitOutcome.Stopped;
			}

			bool nonLethalBlunt = p.IsRubber || isBlankOrFlash;
			ZDamageType dmgType = isBlankOrFlash
				? ZDamageType.Club
				: (p.IsRubber ? (armorWillStop ? ZDamageType.Bullet : ZDamageType.Club) : ZDamageType.Bullet);

			victim.Organism?.ApplyDamage( new ZDamageRequest
			{
				Amount = impactDmg,
				Type = dmgType,
				Position = impactPos,
				Origin = segStart,
				Direction = dir,
				Force = dir * hitForceMag,
				BoneName = bone,
				HitGroup = hg,
				Attacker = p.Attacker,
				WeaponId = p.WeaponId,
				Penetration = pen,
				Diameter = p.Diameter,
				ShockMul = effShockMul,
				PainMul = effPainMul,
				IsRubber = nonLethalBlunt,
				IsTranquilizer = false
			} );

			string hitOrgs = victim.Organism?.LastHitOrgansSummary ?? "";
			string armorTag = armorWillStop ? " [ARMOR]" : "";
			string rewTag = $" [REW {rewindSec * 1000f:F0}ms]";
			debugHitLabel = string.IsNullOrEmpty( hitOrgs )
				? $"{hg.ToString().ToUpper()}{armorTag}{rewTag} ({impactDmg:F0})"
				: $"{hg.ToString().ToUpper()} [{hitOrgs}]{armorTag}{rewTag} ({impactDmg:F0})";

			if ( !armorWillStop )
				BroadcastImpactSound( scene, impactPos, nonLethalBlunt ? ZSounds.MeleeFlesh : ZSounds.ImpactFlesh, 0.85f, Game.Random.Float( 0.94f, 1.06f ), ref audioBudget );

			if ( p.IsIncendiary && !armorWillStop && victim.Organism.IsValid() && victim.Organism.Alive )
			{
				victim.Organism.BurnUntil = MathF.Max( victim.Organism.BurnUntil, Time.Now + 4f );
				ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastFlameSplashRpc( impactPos, SafeLookAt( rwHit.HitNormal ), 0.55f, 0.9f, false );
			}

			if ( !nonLethalBlunt && !p.IsShrapnel && !victim.IsBot && victim.Organism.IsValid() && victim.Organism.Alive && !victim.Organism.Otrub )
			{
				float badass = Math.Clamp( victim.Organism.RecoilMul, 0.2f, 1.5f );
				victim.ClientAddSuppressionRawRpc( 10f * badass );
			}

			if ( hg == ZHitGroup.Head && !armorWillStop && !nonLethalBlunt && (victim.Organism?.Pulse ?? 0f) > 30f && !(victim.Organism?.HeadAmputated ?? false) && Game.Random.Int( 1, 4 ) == 1 )
			{
				var squirtHub = ZBallisticsAudioHub.GetOrCreate( scene );
				squirtHub?.BroadcastBoneBloodSquirtRpc( victim.GameObject.Id, "ValveBiped.Bip01_Head1", impactPos, -dir * 2f, 250, true );
				squirtHub?.BroadcastBoneBloodSquirtRpc( victim.GameObject.Id, "ValveBiped.Bip01_Head1", impactPos + dir * 8f, dir * 2f, 250, true );
			}

			// Apply physical impulse to live faked ragdoll pelvis/nearest body
			if ( snap.IsFaked && victim.Fake?.RagdollPhysics.IsValid() == true )
			{
				var mp = victim.Fake.RagdollPhysics;
				PhysicsBody bestBody = null;
				float bestD = float.MaxValue;
				foreach ( var part in mp.Bodies )
				{
					var b = part.Component?.PhysicsBody;
					if ( b is null || !b.IsValid() ) continue;
					float d = b.Position.DistanceSquared( impactPos );
					if ( d < bestD ) { bestD = d; bestBody = b; }
				}
				bestBody?.ApplyImpulseAt( bestBody.Position, dir * force * 160f * physSpeedMul );
			}

			if ( !armorWillStop && pen > 14f && !nonLethalBlunt && !p.IsBuckshot && hopCount < 6 )
			{
				nextPos = rwHit.HitPos + dir * 18f;
				nextDir = dir;
				nextDmg = isPhysBullet ? dmg : (dmg * 0.55f);
				nextForce = force * 0.4f;
				nextPen = pen - 10f;
				consumedDist = 18f;
				nextExtraIgnore = victim.GameObject;
				if ( isPhysBullet )
					physOutSpeedLen = MathF.Max( physSpeedLen * 0.72f, 200f );
				return HitOutcome.Penetrate;
			}
			return HitOutcome.Stopped;
		}
		finally
		{
			_activeRewoundVictim = null;
			_activeRewoundSnap = null;
		}
	}

	private static HitOutcome ResolveImpact(
		Scene scene, SceneTraceResult tr, Vector3 segStart, Vector3 dir, float dmg, float force, float pen,
		ZBulletParams p, int penCount, int ricCount, bool isBlood, bool isBlankOrFlash,
		bool isPhysBullet, float physSpeedLen, float physStartLen, float physAirResist, float physMassGrams,
		ref int audioBudget,
		out Vector3 nextPos, out Vector3 nextDir, out float nextDmg, out float nextForce, out float nextPen,
		out float consumedDist, out GameObject nextExtraIgnore, out float physOutSpeedLen,
		out string debugHitLabel, out bool hitFlesh )
	{
		nextPos = tr.HitPosition;
		nextDir = dir;
		nextDmg = dmg;
		nextForce = force;
		nextPen = pen;
		consumedDist = 0f;
		nextExtraIgnore = null;
		physOutSpeedLen = physSpeedLen;
		debugHitLabel = "";
		hitFlesh = false;

		int hopCount = penCount + ricCount;
		float physSpeedMul = isPhysBullet && physStartLen > 1f ? Math.Clamp( physSpeedLen / physStartLen, 0.05f, 1.2f ) : 1f;
		// For physical bullets, dmg passed in is the base un-attenuated damage so penetration/ricochet never double-compounds Sqrt(speedMul)
		float impactDmg = isPhysBullet ? (dmg * MathF.Sqrt( physSpeedMul )) : dmg;
		float ammoBaseForce = GetAmmoBaseForce( p.AmmoType, p.IsShrapnel );

		// 0. Explosive projectile (exact sh_ammostuff.lua:275-309 for AGS-30 30x29mm: r=100, dmg=50, 600 shrapnel @ 40 dmg, force 4, pen 8, 567 HU)
		if ( p.IsExplosive )
		{
			ZBlastUtil.Detonate(
				scene, tr.HitPosition + tr.Normal * 4f,
				radius: 100f, damage: 50f, shrapnelCount: 600,
				attacker: p.Attacker, weaponId: p.WeaponId,
				ignite: false, shrapnelDmg: 40f, shrapnelPen: 8f, shrapnelMaxDist: 567f,
				concussionRadiusOverride: 250f, shrapnelForce: 4f );
			return HitOutcome.Stopped;
		}

		// 1. Living player or fake ragdoll
		var hitPly = tr.GameObject?.GetComponentInParent<ZPlayer>();
		var hitBridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
		var victim = hitPly ?? hitBridge?.OwnerPlayer;
		if ( victim.IsValid() && (victim != p.ShooterPlayer || ricCount > 0) )
		{
			// Blood ammo special behavior (sh_ammostuff.lua:69-98)
			if ( isBlood )
			{
				if ( victim.Organism.IsValid() && victim.Organism.Alive )
				{
					victim.Organism.PainAdd = MathF.Min( victim.Organism.PainAdd + 60f, 150f );
					victim.Organism.Disorientation = MathF.Min( victim.Organism.Disorientation + 5f, 10f );
				}
				ZGameManager.Current?.BroadcastBloodImpact( tr.HitPosition - dir * 3f, tr.Normal, dir, 48f );
				BroadcastImpactSound( scene, tr.HitPosition, ZSounds.ImpactFlesh, 0.8f, 1f, ref audioBudget );
				return HitOutcome.Stopped;
			}

			// Accurate anatomical hitgroup resolution for standing, crouching, leaning, AND faked ragdoll targets
			ResolvePlayerHitGroup( victim, hitBridge, tr, segStart, dir, out string bone, out ZHitGroup hg, out Vector3 impactPos );

			bool armorWillStop = WouldArmorStop( victim, hg, dir, pen, impactPos );
			float effShockMul = p.ShockMul > 0f ? p.ShockMul : GetWeaponShockMultiplier( p.WeaponId );
			float effPainMul = p.PainMul > 0f ? p.PainMul : GetWeaponPainMultiplier( p.WeaponId );
			float hitForceMag = force * ammoBaseForce * physSpeedMul;

			// Tranquilizer dart: blocked cleanly by solid ballistic armor; otherwise non-lethal Club tranquilizer
			if ( p.IsTranquilizer )
			{
				if ( armorWillStop )
				{
					BroadcastImpactSound( scene, impactPos, ZSounds.ImpactMetal, 0.55f, 1.35f, ref audioBudget );
					ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastSparkBurstRpc( impactPos, SafeLookAt( tr.Normal ), 0.45f, false, 0.45f );
					return HitOutcome.Stopped;
				}
				victim.Organism?.ApplyDamage( new ZDamageRequest
				{
					Amount = MathF.Min( impactDmg, 5f ),
					Type = ZDamageType.Club,
					Position = impactPos,
					Origin = segStart,
					Direction = dir,
					Force = dir * hitForceMag,
					BoneName = bone,
					HitGroup = hg,
					Attacker = p.Attacker,
					WeaponId = p.WeaponId,
					Penetration = 0f,
					Diameter = p.Diameter,
					ShockMul = effShockMul,
					PainMul = effPainMul,
					IsRubber = true,
					IsTranquilizer = true
				} );
				BroadcastImpactSound( scene, impactPos, ZSounds.MeleeFlesh, 0.55f, 1.2f, ref audioBudget );
				return HitOutcome.Stopped;
			}

			// Exact Lua dmgtype parity (sh_ammostuff.lua):
			// - Blank/Flash Defense (9mmpakblank, 9mmpakflashdefense, 18x45mmflashdefense) -> DMG_CLUB + non-bleeding
			// - Rubber/Beanbag/Traumatic -> DMG_CLUB (or Bullet when armor stops it so armor attenuates blunt shock)
			// - All live bullets & shotgun pellets (12/70, 23x75, 20/70, Metal Debris) -> DMG_BULLET (Lua comments out DMG_BUCKSHOT!)
			bool nonLethalBlunt = p.IsRubber || isBlankOrFlash;
			ZDamageType dmgType = isBlankOrFlash
				? ZDamageType.Club
				: (p.IsRubber ? (armorWillStop ? ZDamageType.Bullet : ZDamageType.Club) : ZDamageType.Bullet);

			victim.Organism?.ApplyDamage( new ZDamageRequest
			{
				Amount = impactDmg,
				Type = dmgType,
				Position = impactPos,
				Origin = segStart,
				Direction = dir,
				Force = dir * hitForceMag,
				BoneName = bone,
				HitGroup = hg,
				Attacker = p.Attacker,
				WeaponId = p.WeaponId,
				Penetration = pen,
				Diameter = p.Diameter,
				ShockMul = effShockMul,
				PainMul = effPainMul,
				IsRubber = nonLethalBlunt,
				IsTranquilizer = false
			} );

			hitFlesh = true;
			string hitOrgs = victim.Organism?.LastHitOrgansSummary ?? "";
			string armorTag = armorWillStop ? " [ARMOR]" : "";
			debugHitLabel = string.IsNullOrEmpty( hitOrgs )
				? $"{hg.ToString().ToUpper()}{armorTag} ({impactDmg:F0})"
				: $"{hg.ToString().ToUpper()} [{hitOrgs}]{armorTag} ({impactDmg:F0})";

			if ( !armorWillStop )
				BroadcastImpactSound( scene, impactPos, nonLethalBlunt ? ZSounds.MeleeFlesh : ZSounds.ImpactFlesh, 0.85f, Game.Random.Float( 0.94f, 1.06f ), ref audioBudget );

			// Incendiary round ignites unarmored / penetrated targets
			if ( p.IsIncendiary && !armorWillStop && victim.Organism.IsValid() && victim.Organism.Alive )
			{
				victim.Organism.BurnUntil = MathF.Max( victim.Organism.BurnUntil, Time.Now + 4f );
				ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastFlameSplashRpc( impactPos, SafeLookAt( tr.Normal ), 0.55f, 0.9f, false );
			}

			// Direct-hit suppression impulse without bogus flyby sonic crack (cl_utility.lua:282-286)
			if ( !nonLethalBlunt && !p.IsShrapnel && !victim.IsBot && victim.Organism.IsValid() && victim.Organism.Alive && !victim.Organism.Otrub )
			{
				float badass = Math.Clamp( victim.Organism.RecoilMul, 0.2f, 1.5f );
				victim.ClientAddSuppressionRawRpc( 10f * badass );
			}

			// 25% headshot 250-tick bone-tracked arterial entry/exit bloodsquirt (sv_input.lua:1013-1033)
			if ( hg == ZHitGroup.Head && !armorWillStop && !nonLethalBlunt && (victim.Organism?.Pulse ?? 0f) > 30f && !(victim.Organism?.HeadAmputated ?? false) && Game.Random.Int( 1, 4 ) == 1 )
			{
				var squirtHub = ZBallisticsAudioHub.GetOrCreate( scene );
				squirtHub?.BroadcastBoneBloodSquirtRpc( victim.GameObject.Id, "ValveBiped.Bip01_Head1", impactPos, -dir * 2f, 250, true );
				squirtHub?.BroadcastBoneBloodSquirtRpc( victim.GameObject.Id, "ValveBiped.Bip01_Head1", impactPos + dir * 8f, dir * 2f, 250, true );
			}

			// Apply ragdoll impulse if faked
			if ( hitBridge.IsValid() && tr.Body is not null )
				tr.Body.ApplyImpulseAt( impactPos, dir * force * 160f * physSpeedMul );

			// Over-penetration through flesh for high-pen rounds (hitscan AND physical bullets/crossbow/bow; only if armor did NOT stop it)
			if ( !armorWillStop && pen > 14f && !nonLethalBlunt && !p.IsBuckshot && hopCount < 6 )
			{
				nextPos = tr.HitPosition + dir * 18f;
				nextDir = dir;
				nextDmg = isPhysBullet ? dmg : (dmg * 0.55f);
				nextForce = force * 0.4f;
				nextPen = pen - 10f;
				consumedDist = 18f;
				nextExtraIgnore = victim.GameObject;
				if ( isPhysBullet )
					physOutSpeedLen = MathF.Max( physSpeedLen * 0.72f, 200f );
				return HitOutcome.Penetrate;
			}
			return HitOutcome.Stopped;
		}

		// 2. Check corpse
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( corpse.IsValid() )
		{
			bool corpseWasDrained = corpse.Blood <= 100f;
			corpse.OnDamage( new DamageInfo( impactDmg, p.Attacker, null ) { Position = tr.HitPosition, Origin = segStart, Impulse = dir * force * 180f * physSpeedMul } );
			// ZCorpse.OnDamage already broadcasts full SpawnBloodImpactSpray when Blood > 100; emit a small residual venous splatter on drained corpses too
			if ( corpseWasDrained && !p.IsRubber && !isBlankOrFlash && !p.IsTranquilizer && (audioBudget > 0 || !p.IsBuckshot) )
				ZGameManager.Current?.BroadcastBloodImpact( tr.HitPosition - dir * 3f, tr.Normal, dir, Math.Clamp( impactDmg * 0.55f, 12f, 26f ) );
			BroadcastImpactSound( scene, tr.HitPosition, p.IsRubber || isBlankOrFlash || p.IsTranquilizer ? ZSounds.MeleeFlesh : ZSounds.ImpactFlesh, 0.7f, Game.Random.Float( 0.94f, 1.06f ), ref audioBudget );
			if ( pen > 14f && !p.IsRubber && !isBlankOrFlash && !p.IsTranquilizer && !p.IsBuckshot && hopCount < 6 )
			{
				nextPos = tr.HitPosition + dir * 16f;
				nextDir = dir;
				nextDmg = isPhysBullet ? dmg : (dmg * 0.6f);
				nextForce = force * 0.45f;
				nextPen = pen - 8f;
				consumedDist = 16f;
				nextExtraIgnore = corpse.GameObject;
				if ( isPhysBullet )
					physOutSpeedLen = MathF.Max( physSpeedLen * 0.76f, 200f );
				return HitOutcome.Penetrate;
			}
			return HitOutcome.Stopped;
		}

		// 3. Check explosive prop / loot prop / flammable leak / door / placed explosives / shootable tool entities
		var expProp = tr.GameObject?.GetComponentInParent<ZExplosiveProp>();
		if ( expProp.IsValid() && !p.IsTranquilizer )
			expProp.TakeHit( p.IsRubber || isBlankOrFlash ? impactDmg * 0.25f : impactDmg, p.Attacker, isBurn: p.IsIncendiary );

		var lootProp = tr.GameObject?.GetComponentInParent<ZLootProp>();
		if ( lootProp.IsValid() && !lootProp.IsBroken && !p.IsTranquilizer )
			lootProp.TakeDamage( p.IsRubber || isBlankOrFlash ? impactDmg * 0.25f : impactDmg, p.Attacker?.GetComponentInParent<ZPlayer>() );

		var gasLeak = tr.GameObject?.GetComponentInParent<ZGasLeak>();
		if ( gasLeak.IsValid() && !p.IsRubber && !isBlankOrFlash && !p.IsTranquilizer )
			gasLeak.PunchHole( tr.HitPosition, tr.Normal );

		var placed = tr.GameObject?.GetComponentInParent<ZPlacedExplosive>();
		if ( placed.IsValid() && !p.IsTranquilizer && ((!p.IsRubber && !isBlankOrFlash) || impactDmg >= 25f) )
			placed.OnDamage( new DamageInfo( impactDmg, p.Attacker, null ) { Position = tr.HitPosition, Origin = segStart } );

		var dudRocket = tr.GameObject?.GetComponentInParent<ZUnexplodedRocket>();
		if ( dudRocket.IsValid() && !p.IsTranquilizer )
			dudRocket.OnDamage( new DamageInfo( impactDmg, p.Attacker, null ) { Position = tr.HitPosition, Origin = segStart } );

		var wedge = tr.GameObject?.GetComponentInParent<ZDoorWedge>();
		if ( wedge.IsValid() && !p.IsTranquilizer )
			wedge.OnDamage( new DamageInfo( impactDmg, p.Attacker, null ) { Position = tr.HitPosition, Origin = segStart } );

		var detector = tr.GameObject?.GetComponentInParent<ZMotionDetector>();
		if ( detector.IsValid() && !p.IsTranquilizer )
			detector.OnDamage( new DamageInfo( impactDmg, p.Attacker, null ) { Position = tr.HitPosition, Origin = segStart } );

		var thrownNade = tr.GameObject?.GetComponentInParent<ZThrownGrenade>();
		if ( thrownNade.IsValid() && !p.IsTranquilizer )
			thrownNade.OnDamage( new DamageInfo( impactDmg, p.Attacker, null ) { Position = tr.HitPosition, Origin = segStart } );

		var door = tr.GameObject?.GetComponentInParent<ZDoor>();
		if ( door.IsValid() && !p.IsTranquilizer )
			door.DamageDoor( impactDmg * (p.IsBuckshot ? 2.2f : (p.IsRubber || isBlankOrFlash) ? 0.3f : 1.0f), p.Attacker, dir );

		if ( tr.Body is not null && tr.Body.BodyType == PhysicsBodyType.Dynamic )
			tr.Body.ApplyImpulseAt( tr.HitPosition, dir * force * 120f * physSpeedMul );

		// 4. Surface impact FX (broadcast to ALL clients + parent decals to doors/dynamic props), hardness, gas ignition & close-range powder shake
		float hardness = GetSurfaceHardness( tr.Surface, out string hitSnd, out string hitFx, out string decalFx, out bool hardMat, out bool isMetal );
		var fxHub = ZBallisticsAudioHub.GetOrCreate( scene );
		var decalParentId = ZBallisticsAudioHub.GetMovableDecalParentId( tr.GameObject, tr.Body );

		bool useCombinedWorldImpact = !p.IsRubber && !p.IsTranquilizer && !p.IsShrapnel && !isPhysBullet
			&& penCount == 0 && ricCount == 0 && p.SkipWorldImpactSteamId != 0 && fxHub is not null;
		if ( useCombinedWorldImpact )
		{
			float sndVol = audioBudget > 0 ? 0.75f : 0f;
			if ( audioBudget > 0 ) audioBudget--;
			fxHub.BroadcastBulletWorldImpactRpc( tr.HitPosition, tr.Normal, hitFx, decalFx, hitSnd, sndVol, Game.Random.Float( 0.94f, 1.06f ), isMetal, decalParentId, p.SkipWorldImpactSteamId );
			if ( p.IsIncendiary )
			{
				fxHub.BroadcastFlameSplashRpc( tr.HitPosition + tr.Normal * 2f, SafeLookAt( tr.Normal ), 0.7f, 1.1f, false );
				ZBloodSystem.IgniteGasNear( scene, tr.HitPosition, 80f, p.Attacker );
			}
			else if ( hardMat )
			{
				ZBloodSystem.IgniteGasNear( scene, tr.HitPosition, 48f, p.Attacker );
			}
			if ( hardMat && tr.Distance <= 400f && (force >= 35f || Game.Random.Int( 1, 3 ) == 2) )
				ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 3f, 1f, 1f, 128f );
		}
		else
		{
			BroadcastImpactSound( scene, tr.HitPosition, p.IsRubber || p.IsTranquilizer ? ZSounds.MeleeConcrete : hitSnd, p.IsTranquilizer ? 0.45f : 0.75f, Game.Random.Float( 0.94f, 1.06f ), ref audioBudget );

			if ( !p.IsRubber && !p.IsTranquilizer )
			{
				fxHub?.BroadcastPrefabFxRpc( hitFx, tr.HitPosition, SafeLookAt( tr.Normal ), 2.5f, 0.75f, Guid.Empty );
				if ( !string.IsNullOrEmpty( decalFx ) )
					fxHub?.BroadcastPrefabFxRpc( decalFx, tr.HitPosition + tr.Normal * 0.3f, SafeLookAt( -tr.Normal ), 45f, 0.75f, decalParentId );
				if ( isMetal )
					fxHub?.BroadcastSparkBurstRpc( tr.HitPosition + tr.Normal * 0.5f, SafeLookAt( tr.Normal ), 0.65f, false, 0.65f );

				if ( p.IsIncendiary )
				{
					fxHub?.BroadcastFlameSplashRpc( tr.HitPosition + tr.Normal * 2f, SafeLookAt( tr.Normal ), 0.7f, 1.1f, false );
					ZBloodSystem.IgniteGasNear( scene, tr.HitPosition, 80f, p.Attacker );
				}
				else if ( hardMat )
				{
					ZBloodSystem.IgniteGasNear( scene, tr.HitPosition, 48f, p.Attacker );
				}

				if ( hardMat && tr.Distance <= 400f && (force >= 35f || Game.Random.Int( 1, 3 ) == 2) )
					ZGameManager.Current?.BroadcastScreenShake( tr.HitPosition, 3f, 1f, 1f, 128f );
			}
		}

		if ( p.IsTranquilizer ) return HitOutcome.Stopped;

		// 5A. Physical bullet ricochet / material-drag penetration (phys_bullets/sh_plugin.lua:719-782, 875-975)
		if ( isPhysBullet )
		{
			if ( physSpeedLen < 2500f || hopCount >= 6 )
				return HitOutcome.Stopped;

			float dotN = Math.Clamp( Vector3.Dot( tr.Normal, dir ), -1f, 1f );
			float angDiff = -(MathX.RadianToDegree( MathF.Acos( dotN ) ) - 180f);
			float grazingDeg = 90f - angDiff;
			float ricFrac = Math.Clamp( grazingDeg / 90f, 0f, 1f );

			bool wantRicochet = !p.NoRicochet && (grazingDeg + Game.Random.Float( -15f, 15f )) <= (60f * hardness * 0.6f);
			if ( wantRicochet )
			{
				float resistMul = hardness * 0.01f;
				float newLen = physSpeedLen - MathF.Min( resistMul * physAirResist * 140f * ricFrac * physSpeedLen * physSpeedLen, physSpeedLen );
				if ( newLen < 100f ) return HitOutcome.Stopped;

				if ( !p.IsRubber )
				{
					BroadcastImpactPool( scene, tr.HitPosition, "ricochet", 0.72f, Game.Random.Float( 0.9f, 1.1f ), 2200f, ref audioBudget );
					// Step 4 already placed decalFx and metal sparks; only add ricochet sparks on non-metal hard surfaces (concrete/stone/tile)
					if ( hardMat && !isMetal )
						fxHub?.BroadcastSparkBurstRpc( tr.HitPosition + tr.Normal * 0.5f, SafeLookAt( tr.Normal ), 0.7f, false, 0.65f );
				}

				var scatter = new Vector3(
					Game.Random.Float( -1f, 1f ) * 0.3f,
					Game.Random.Float( -1f, 1f ) * 0.3f,
					Game.Random.Float( -1f, 1f ) * 0.3f ) * ricFrac;
				nextDir = (Vector3.Reflect( dir, tr.Normal ) + scatter).Normal;
				nextPos = tr.HitPosition + tr.Normal * 1.25f;
				// Exact phys_bullets/sh_plugin.lua:550: velocity loss (newLen / startLen) scales impactDmg via Sqrt, so base dmg stays un-compounded (except rubber 0.4x)
				nextDmg = p.IsRubber ? dmg * 0.4f : dmg;
				nextForce = force / 3f;
				nextPen = p.IsRubber ? pen * 0.4f : pen;
				physOutSpeedLen = newLen;
				return HitOutcome.Ricochet;
			}

			if ( p.IsRubber ) return HitOutcome.Stopped;
			var physAmmo = !p.IsShrapnel && !string.IsNullOrEmpty( p.AmmoType ) ? ZAmmoDatabase.Get( p.AmmoType ) : null;
			if ( physAmmo is not null && physAmmo.PhysPenetrationMul <= 0f ) return HitOutcome.Stopped;

			// PhysBullet wall penetration with CalcVelocityLostInMaterial (sh_plugin.lua:476, 761-764, 879-883)
			float penPowerP = pen * 3f;
			float maxPenDistP = MathF.Min( penPowerP / MathF.Max( hardness, 0.05f ) * 0.4f, 100f );
			for ( float step = 5f; step <= maxPenDistP; step += 5f )
			{
				var probe = tr.HitPosition + dir * step;
				var backTr = scene.Trace.Ray( probe, tr.HitPosition )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( !backTr.StartedSolid && backTr.Hit )
				{
					float thickness = MathF.Max( tr.HitPosition.Distance( backTr.HitPosition ), 1f );
					float entryResist = MathF.Min( (hardness * 0.01f) * physAirResist / MathF.Max( pen * 0.1f, 0.1f ) * 200000000f / MathF.Max( physMassGrams, 1f ), physSpeedLen );
					float lenAfterEntry = MathF.Max( physSpeedLen - entryResist, 0f );
					float newLen = MathF.Max( lenAfterEntry - (hardness * 2f) * (thickness * thickness), 0f );
					float remPenP = pen - (penPowerP * thickness / MathF.Max( maxPenDistP, 1f ) / 3f);
					if ( newLen >= 100f && remPenP > 0f )
					{
						var exitNorm = backTr.Normal.LengthSquared > 0.01f ? backTr.Normal : dir;
						var exitParentId = ZBallisticsAudioHub.GetMovableDecalParentId( backTr.GameObject, backTr.Body );
						if ( !string.IsNullOrEmpty( decalFx ) )
							fxHub?.BroadcastPrefabFxRpc( decalFx, backTr.HitPosition + exitNorm * 0.3f, SafeLookAt( -exitNorm ), 45f, 0.75f, exitParentId );
						fxHub?.BroadcastPrefabFxRpc( hitFx, backTr.HitPosition + exitNorm * 1f, SafeLookAt( exitNorm ), 2.5f, 0.75f, Guid.Empty );
						nextDir = dir;
						nextPos = backTr.HitPosition + exitNorm * 0.5f + dir * 1.5f;
						// Exact phys_bullets/sh_plugin.lua:550: velocity loss in material attenuates impactDmg via Sqrt(newLen / startLen); keep base dmg at 0.85x (no double-compounding!)
						nextDmg = dmg * 0.85f;
						nextForce = force / 3f;
						nextPen = remPenP;
						consumedDist = thickness + 1.5f;
						physOutSpeedLen = newLen;
						return HitOutcome.Penetrate;
					}
					break;
				}
			}
			return HitOutcome.Stopped;
		}

		// 5B. Hitscan ricochet vs wall penetration vs dead-band bulletdrop (sh_bullet.lua:54-277)
		float approachDeg = -MathX.RadianToDegree( MathF.Asin( Math.Clamp( Vector3.Dot( tr.Normal, dir ), -1f, 1f ) ) );
		float maxRicAngle = 60f * hardness * (p.NoRicochet ? 0f : 1f);

		if ( !p.NoRicochet && approachDeg < maxRicAngle * 0.7f && hopCount < 6 )
		{
			if ( !p.IsRubber )
			{
				BroadcastImpactPool( scene, tr.HitPosition, "ricochet", 0.72f, Game.Random.Float( 0.9f, 1.1f ), 2200f, ref audioBudget );
				// Step 4 already placed decalFx and metal sparks; only add ricochet sparks on non-metal hard surfaces
				if ( hardMat && !isMetal )
					fxHub?.BroadcastSparkBurstRpc( tr.HitPosition + tr.Normal * 0.5f, SafeLookAt( tr.Normal ), 0.7f, false, 0.65f );
			}
			// Exact sh_bullet.lua:227,240-244: straight reflection, non-rubber keeps Penetration unchanged!
			nextDir = Vector3.Reflect( dir, tr.Normal ).Normal;
			nextPos = tr.HitPosition + tr.Normal * 1.25f;
			nextDmg = dmg * (p.IsRubber ? 0.4f : 0.85f);
			nextForce = force / 3f;
			nextPen = p.IsRubber ? pen * 0.4f : pen;
			return HitOutcome.Ricochet;
		}

		if ( !p.IsRubber && approachDeg > maxRicAngle && pen > 0f && hopCount < 6 )
		{
			float penPower = pen * 3f;
			float maxPenDist = MathF.Min( penPower / MathF.Max( hardness, 0.05f ) * 0.4f, 100f );
			for ( float step = 5f; step <= maxPenDist; step += 5f )
			{
				var probe = tr.HitPosition + dir * step;
				var backTr = scene.Trace.Ray( probe, tr.HitPosition )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "projectile" )
					.Run();
				if ( !backTr.StartedSolid && backTr.Hit )
				{
					float thickness = MathF.Max( tr.HitPosition.Distance( backTr.HitPosition ), 1f );
					float remPen = pen - (penPower * thickness / MathF.Max( maxPenDist, 1f ) / 3f);
					if ( remPen > 0f )
					{
						var exitNorm = backTr.Normal.LengthSquared > 0.01f ? backTr.Normal : dir;
						var exitParentId = ZBallisticsAudioHub.GetMovableDecalParentId( backTr.GameObject, backTr.Body );
						if ( !string.IsNullOrEmpty( decalFx ) )
							fxHub?.BroadcastPrefabFxRpc( decalFx, backTr.HitPosition + exitNorm * 0.3f, SafeLookAt( -exitNorm ), 45f, 0.75f, exitParentId );
						fxHub?.BroadcastPrefabFxRpc( hitFx, backTr.HitPosition + exitNorm * 1f, SafeLookAt( exitNorm ), 2.5f, 0.75f, Guid.Empty );
						// Exact sh_bullet.lua:128-129: straight exit direction (zero exit spread deflection)
						nextDir = dir;
						nextPos = backTr.HitPosition + exitNorm * 0.5f + dir * 1.5f;
						nextDmg = dmg * 0.65f;
						nextForce = force / 3f;
						nextPen = remPen;
						consumedDist = thickness + 1.5f;
						return HitOutcome.Penetrate;
					}
					break;
				}
			}
		}
		else if ( !p.NoRicochet && !p.IsRubber && !p.IsShrapnel && approachDeg >= maxRicAngle * 0.7f && approachDeg <= maxRicAngle && Game.Random.Int( 0, 1 ) == 0 )
		{
			// Exact sh_bullet.lua:70,215,266 dead-band ONLY (0.7*MaxRicAngle .. MaxRicAngle): 50% tumbling glowing spark
			ZGameManager.Current?.BroadcastBulletDrop( tr.HitPosition, tr.Normal, dir );
		}

		return HitOutcome.Stopped;
	}

	private static readonly (string Bone, ZHitGroup Group, float Radius)[] StandingBoneProbes =
	[
		("ValveBiped.Bip01_Spine2", ZHitGroup.Chest, 7.5f),
		("ValveBiped.Bip01_Spine1", ZHitGroup.Stomach, 7.0f),
		("ValveBiped.Bip01_Pelvis", ZHitGroup.Pelvis, 7.0f),
		("ValveBiped.Bip01_L_UpperArm", ZHitGroup.LeftArm, 4.5f),
		("ValveBiped.Bip01_L_Forearm", ZHitGroup.LeftArm, 4.0f),
		("ValveBiped.Bip01_R_UpperArm", ZHitGroup.RightArm, 4.5f),
		("ValveBiped.Bip01_R_Forearm", ZHitGroup.RightArm, 4.0f),
		("ValveBiped.Bip01_L_Thigh", ZHitGroup.LeftLeg, 5.5f),
		("ValveBiped.Bip01_L_Calf", ZHitGroup.LeftLeg, 4.5f),
		("ValveBiped.Bip01_R_Thigh", ZHitGroup.RightLeg, 5.5f),
		("ValveBiped.Bip01_R_Calf", ZHitGroup.RightLeg, 4.5f),
	];

	private static bool TryRaySphere( Vector3 ro, Vector3 rd, Vector3 center, float radius, out float tHit )
	{
		tHit = 0f;
		var oc = ro - center;
		float b = Vector3.Dot( oc, rd );
		float c = Vector3.Dot( oc, oc ) - radius * radius;
		float disc = b * b - c;
		if ( disc < 0f ) return false;
		float s = MathF.Sqrt( disc );
		float t0 = -b - s;
		float t1 = -b + s;
		if ( t1 < 0f ) return false;
		tHit = t0 > 0f ? t0 : 0f;
		return true;
	}

	internal static bool TryGetVictimSkullCenter( ZPlayer victim, bool isFaked, out Vector3 skullCenter, out Vector3 neckCenter )
	{
		skullCenter = Vector3.Zero;
		neckCenter = Vector3.Zero;
		if ( !victim.IsValid() ) return false;
		if ( _activeRewoundVictim is not null && victim == _activeRewoundVictim && _activeRewoundSnap is not null )
		{
			skullCenter = _activeRewoundSnap.SkullCenter;
			neckCenter = _activeRewoundSnap.NeckCenter;
			return true;
		}
		if ( isFaked && victim.Fake.IsValid() )
		{
			var htx = victim.Fake.GetHeadTransform();
			if ( float.IsFinite( htx.Position.x ) )
			{
				skullCenter = htx.Position + htx.Rotation.Up * 1.5f;
				neckCenter = htx.Position - htx.Rotation.Up * 5.0f;
				return true;
			}
		}
		if ( victim.TryGetBoneWorld( "ValveBiped.Bip01_Head1", out var hb, out _ ) && float.IsFinite( hb.Position.x ) )
		{
			Vector3 upAxis = Vector3.Up;
			if ( victim.TryGetBoneWorld( "ValveBiped.Bip01_Neck1", out var nb, out _ ) && float.IsFinite( nb.Position.x ) )
			{
				neckCenter = nb.Position;
				var delta = hb.Position - nb.Position;
				if ( delta.LengthSquared > 0.25f ) upAxis = delta.Normal;
			}
			else
			{
				neckCenter = hb.Position - Vector3.Up * 4.5f;
			}
			skullCenter = hb.Position + upAxis * 3.2f;
			return true;
		}
		return false;
	}

	internal static void ResolvePlayerHitGroup(
		ZPlayer victim, ZRagdollBridge hitBridge, SceneTraceResult tr, Vector3 segStart, Vector3 dir,
		out string bone, out ZHitGroup hg, out Vector3 hitPos )
	{
		hitPos = tr.HitPosition;
		bone = "";
		hg = ZHitGroup.Generic;
		bool hasRay = dir.LengthSquared > 0.0001f;
		var rayDir = hasRay ? dir.Normal : Vector3.Forward;
		bool isFaked = hitBridge.IsValid() || (victim.Fake?.IsFaked ?? false);

		// 1. Faked / ragdolled player: resolve exact ModelPhysics body bone via impact relay or PhysicsBody table
		if ( isFaked )
		{
			var relay = tr.GameObject?.GetComponent<ZFakeRagdollImpactRelay>()
				?? tr.GameObject?.GetComponentInParent<ZFakeRagdollImpactRelay>();
			if ( relay.IsValid() && !string.IsNullOrEmpty( relay.BoneName ) )
			{
				bone = relay.BoneName;
				hg = relay.HitGroup;
			}
			else if ( victim.Fake.IsValid() )
			{
				string resolved = victim.Fake.ResolvePhysicsBodyBone( tr.Body, tr.HitPosition );
				if ( !string.IsNullOrEmpty( resolved ) )
				{
					bone = resolved;
					ZMath.BoneToHitGroupName( bone, out hg );
				}
			}
			if ( hg == ZHitGroup.Generic && !string.IsNullOrEmpty( tr.Hitbox?.Bone?.Name ) )
			{
				bone = tr.Hitbox.Bone.Name;
				ZMath.BoneToHitGroupName( bone, out hg );
			}
			// If ray intersects the ragdoll skull sphere at/before the hit point, always classify as Head
			if ( hasRay && hg != ZHitGroup.Head && TryGetVictimSkullCenter( victim, true, out var ragSkull, out _ )
				&& TryRaySphere( segStart, rayDir, ragSkull, 5.8f, out float tRagSkull ) && tRagSkull <= tr.Distance + 4.5f )
			{
				hg = ZHitGroup.Head;
				bone = "ValveBiped.Bip01_Head1";
				hitPos = segStart + rayDir * tRagSkull;
			}
			if ( hg == ZHitGroup.Generic ) { hg = ZHitGroup.Chest; bone = "spine_2"; }
			return;
		}

		// 2. Standing / crouching player: test ray directly against live visual GMod/ValveBiped skull sphere first
		// so PlayerController outer capsule hits & crouched/leaning head offsets NEVER misclassify headshots as Chest!
		bool hasSkull = TryGetVictimSkullCenter( victim, false, out var skullCenter, out var neckCenter );
		if ( hasRay && hasSkull && TryRaySphere( segStart, rayDir, skullCenter, 6.0f, out float tSkull ) )
		{
			// Accept if hit stopped on PlayerController capsule (tr.Hitbox == null) OR skull lies along the bullet line
			if ( tr.Hitbox is null || tSkull <= tr.Distance + 12f )
			{
				hg = ZHitGroup.Head;
				bone = "ValveBiped.Bip01_Head1";
				hitPos = segStart + rayDir * tSkull;
				return;
			}
		}

		if ( !string.IsNullOrEmpty( tr.Hitbox?.Bone?.Name ) )
		{
			bone = tr.Hitbox.Bone.Name;
			ZMath.BoneToHitGroupName( bone, out hg );
			return;
		}

		// 3. Capsule fallback (tr.Hitbox == null): test neck sphere, then live anatomical skeleton bones
		if ( hasRay && hasSkull && TryRaySphere( segStart, rayDir, neckCenter, 4.2f, out float tNeck ) && tNeck <= tr.Distance + 18f )
		{
			hg = ZHitGroup.Neck;
			bone = "ValveBiped.Bip01_Neck1";
			hitPos = segStart + rayDir * tNeck;
			return;
		}

		if ( hasRay )
		{
			float bestScore = float.MaxValue;
			string bestBone = null;
			ZHitGroup bestHg = ZHitGroup.Generic;
			Vector3 bestPt = hitPos;
			for ( int i = 0; i < StandingBoneProbes.Length; i++ )
			{
				var probe = StandingBoneProbes[i];
				if ( !victim.TryGetBoneWorld( probe.Bone, out var btx, out _ ) || !float.IsFinite( btx.Position.x ) ) continue;
				if ( TryRaySphere( segStart, rayDir, btx.Position, probe.Radius + 2.5f, out float tProbe ) && tProbe <= tr.Distance + 22f )
				{
					float score = tProbe;
					if ( score < bestScore )
					{
						bestScore = score;
						bestBone = probe.Bone;
						bestHg = probe.Group;
						bestPt = segStart + rayDir * tProbe;
					}
				}
			}
			if ( bestHg != ZHitGroup.Generic )
			{
				bone = bestBone;
				hg = bestHg;
				hitPos = bestPt;
				return;
			}
		}

		// 4. Height-fraction fallback (properly scales to 36u DuckedHeight vs 72u BodyHeight!)
		float standH = victim.IsCrouching ? 36f : 72f;
		float fracZ = (tr.HitPosition.z - victim.WorldPosition.z) / standH;
		hg = fracZ > 0.76f ? ZHitGroup.Head
			: fracZ > 0.48f ? ZHitGroup.Chest
			: fracZ > 0.32f ? ZHitGroup.Stomach
			: ZHitGroup.LeftLeg;
		bone = hg == ZHitGroup.Head ? "ValveBiped.Bip01_Head1" : (tr.Bone >= 0 ? tr.Bone.ToString() : "spine_2");
	}

	private static bool WouldArmorStop( ZPlayer victim, ZHitGroup hg, Vector3 hitDirWorld, float penetration, Vector3? hitPos = null )
	{
		if ( !victim.IsValid() || !victim.Armor.IsValid() ) return false;
		Vector3 headFwd, torsoFwd;
		if ( !TryGetActiveRewoundFacing( victim, out headFwd, out torsoFwd ) )
		{
			headFwd = victim.GetEyeTransform().Forward;
			torsoFwd = Rotation.FromYaw( victim.SyncedEyeAngles.yaw ).Forward;
		}
		var slot = victim.Armor.PickBestArmorSlot( hg, hitDirWorld, headFwd, torsoFwd, out var def, out float dur, out _, out float effProt, hitPos );
		if ( slot is null || def is null || dur <= 0.1f || effProt <= 0f ) return false;
		return (effProt - MathF.Max( penetration, 0f )) >= 0f;
	}

	internal static void CheckSuppression( Scene scene, Vector3 start, Vector3 end, ZBulletParams p, HashSet<Guid> alreadySuppressed = null )
	{
		bool unused = false;
		CheckSuppression( scene, start, end, p, alreadySuppressed, ref unused );
	}

	internal static void CheckSuppression( Scene scene, Vector3 start, Vector3 end, ZBulletParams p, HashSet<Guid> alreadySuppressed, ref bool distantCrackSent )
	{
		var seg = end - start;
		float len = seg.Length;
		if ( len < 1f ) return;
		var bulletDir = seg / len;

		// Exact cl_utility.lua:274-279: supersonic shots flying > 5000 HU trigger distant crack across the map!
		if ( !distantCrackSent && !p.IsShrapnel && !p.IsRubber && !p.IsTranquilizer && len > 5000f && p.SpeedMeters > 340f )
		{
			distantCrackSent = true;
			ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastDistantCrackRpc( start + bulletDir * (len * 0.35f) );
		}

		var supPlayers = ZPlayer.GetAllInScene( scene );
		for ( int pi = 0; pi < supPlayers.Count; pi++ )
		{
			var ply = supPlayers[pi];
			if ( !ply.IsValid() || ply == p.ShooterPlayer || !ply.Organism.IsValid() || !ply.Organism.Alive || ply.Organism.Otrub ) continue;
			if ( alreadySuppressed is not null && alreadySuppressed.Contains( ply.GameObject.Id ) ) continue;

			var eye = ply.GetEyeTransform().Position;
			// Clamp projection to the finite line segment [start, end] (prevents suppressing players behind walls or behind shooter!)
			float along = Vector3.Dot( eye - start, bulletDir );
			if ( along < 8f && Vector3.Dot( bulletDir, (eye - start).Normal ) < 0.35f ) continue;
			float clampedAlong = Math.Clamp( along, 0f, len );
			var closest = start + bulletDir * clampedAlong;
			float dist = eye.Distance( closest );
			// No minimum dist cutoff: ultra-close < 6 HU grazes still crack!
			if ( dist >= 180f ) continue;

			// LOS check from closest pass point to victim eye (cl_utility.lua:296)
			var los = scene.Trace.Ray( closest, eye )
				.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup", "projectile" )
				.Run();
			if ( los.Hit ) continue;

			alreadySuppressed?.Add( ply.GameObject.Id );

			// Server adrenaline/fear within 120 HU (sv_util.lua:467-504)
			if ( dist <= 120f )
			{
				ply.Organism.FearAdd = MathF.Min( ply.Organism.FearAdd + 0.2f, 3f );
				ply.Organism.AddNaturalAdrenaline( 0.05f * p.Damage / MathF.Max( dist * 0.5f, 10f ) );
			}

			if ( !ply.IsBot )
			{
				float cosAlign = MathF.Max( MathF.Abs( Vector3.Dot( bulletDir, (start - eye).Normal ) ), 0.15f );
				float invD = Math.Clamp( cosAlign / MathF.Max( dist, 1f ), 0.05f, 0.25f );
				float bulletDmg = MathF.Max( p.Damage / 15f, 1f );
				float badass = Math.Clamp( ply.Organism.RecoilMul, 0.2f, 1.5f );
				float suppAmt = invD * 45f * badass * bulletDmg;
				ply.ClientApplyNearMissRpc( suppAmt, invD, p.Damage, p.SpeedMeters, closest, bulletDir, eye.Distance( start ), badass );
			}
		}
	}

	private static void CheckWaterSplash( Scene scene, Vector3 start, Vector3 end )
	{
		var waterTr = scene.Trace.Ray( start, end ).WithTag( "water" ).HitTriggersOnly().Run();
		if ( !waterTr.Hit )
			waterTr = scene.Trace.Ray( start, end ).WithTag( "water" ).Run();
		if ( waterTr.Hit && !waterTr.StartedSolid )
			ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastPrefabFxRpc( ZModels.FxHitWater, waterTr.HitPosition, SafeLookAt( waterTr.Normal ), 2.5f, 1.0f, Guid.Empty );
	}

	internal static void ResolveSingleSegment(
		Scene scene, Vector3 start, Vector3 end, Vector3 dir, ZBulletParams p, float dmg, float force, float pen,
		int penCount, int ricCount, bool isBlood, GameObject extraIgnore, HashSet<Guid> suppressed,
		float physSpeedLen, float physStartLen, float physAirResist, float physMassGrams,
		out bool stop, out bool hitSomething, out float usedDist, out Vector3 nextPos, out Vector3 nextDir,
		out float nextDmg, out float nextForce, out float nextPen, out float nextSpeedLen,
		out bool ricocheted, out bool penetrated, out GameObject nextExtraIgnore,
		float lagCompSampleTime = 0f, float lagCompRewindSec = 0f )
	{
		stop = false;
		hitSomething = false;
		usedDist = start.Distance( end );
		nextPos = end;
		nextDir = dir;
		nextDmg = dmg;
		nextForce = force;
		nextPen = pen;
		nextSpeedLen = physSpeedLen;
		ricocheted = false;
		penetrated = false;
		nextExtraIgnore = extraIgnore;

		List<RewoundTarget> lagTargets = lagCompSampleTime > 0f && lagCompRewindSec >= 0.005f
			? BuildRewoundTargets( scene, p.ShooterPlayer, lagCompSampleTime, lagCompRewindSec )
			: null;

		var trace = scene.Trace.Ray( start, end )
			.UseHitboxes( true )
			.WithoutTags( "effect", "trigger", "pickup", "projectile" );

		if ( ricCount == 0 && p.ShooterPlayer.IsValid() )
		{
			trace = trace.IgnoreGameObjectHierarchy( p.ShooterPlayer.GameObject );
			if ( p.ShooterPlayer.Fake.IsValid() && p.ShooterPlayer.Fake.RagdollObject.IsValid() )
				trace = trace.IgnoreGameObjectHierarchy( p.ShooterPlayer.Fake.RagdollObject );
		}
		if ( extraIgnore.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( extraIgnore );

		if ( lagTargets is { Count: > 0 } )
		{
			for ( int li = 0; li < lagTargets.Count; li++ )
			{
				var lt = lagTargets[li];
				if ( lt.Player.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( lt.Player.GameObject );
				if ( lt.RagdollGo.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( lt.RagdollGo );
			}
		}

		var tr = trace.Run();
		float maxPlayerDist = tr.Hit ? tr.Distance : usedDist;
		RewoundPlayerHit rwHit = default;
		bool hitRewound = lagTargets is { Count: > 0 }
			&& TryTraceLagCompTargets( lagTargets, start, dir, maxPlayerDist, p.ShooterPlayer, ricCount, extraIgnore, out rwHit );
		var segEnd = hitRewound ? rwHit.HitPos : (tr.Hit ? tr.HitPosition : end);

		if ( !p.IsTranquilizer )
			CheckWaterSplash( scene, start, segEnd );

		if ( penCount == 0 && ricCount == 0 && !p.IsRubber && !p.IsTranquilizer && !p.IsShrapnel )
			CheckSuppression( scene, start, segEnd, p, suppressed );

		if ( hitRewound )
		{
			hitSomething = true;
			usedDist = rwHit.Distance;
			int rwAudioBudget = 2;
			var rwOutcome = ResolveRewoundPlayerHit(
				scene, rwHit, start, dir, dmg, force, pen, p, penCount, ricCount, isBlood, isBlankOrFlash: false,
				isPhysBullet: true, physSpeedLen: physSpeedLen, physStartLen: physStartLen, rewindSec: lagCompRewindSec,
				ref rwAudioBudget,
				out var rwOutPos, out var rwOutDir, out float rwOutDmg, out float rwOutForce, out float rwOutPen,
				out float rwConsumedDist, out var rwOutIgnore, out float rwOutSpeedLen, out var rwDebugLabel );

			string rwLbl = p.IsShrapnel
				? (string.IsNullOrEmpty( rwDebugLabel ) ? "SHRAP" : $"SHRAP {rwDebugLabel}")
				: rwDebugLabel;
			ZHostDebugOverlay.EmitHostBulletTrace( scene, start, segEnd, p.Origin, ZDebugTraceKind.FleshHit, rwLbl, !p.IsShrapnel && penCount == 0 && ricCount == 0 && start.DistanceSquared( p.Origin ) < 400f );

			usedDist += rwConsumedDist;
			if ( rwOutcome == HitOutcome.Penetrate )
			{
				penetrated = true;
				nextPos = rwOutPos;
				nextDir = rwOutDir;
				nextDmg = rwOutDmg;
				nextForce = rwOutForce;
				nextPen = rwOutPen;
				nextSpeedLen = rwOutSpeedLen;
				nextExtraIgnore = rwOutIgnore;
				return;
			}
			stop = true;
			return;
		}

		if ( !tr.Hit )
		{
			var segKind = ricCount > 0 ? ZDebugTraceKind.Ricochet : penCount > 0 ? ZDebugTraceKind.Penetration : (p.IsShrapnel ? ZDebugTraceKind.Shrapnel : ZDebugTraceKind.Primary);
			ZHostDebugOverlay.EmitHostBulletTrace( scene, start, end, p.Origin, segKind, "", !p.IsShrapnel && penCount == 0 && ricCount == 0 && start.DistanceSquared( p.Origin ) < 400f );
			return;
		}
		if ( tr.StartedSolid )
		{
			var solidPly = tr.GameObject?.GetComponentInParent<ZPlayer>();
			var solidBridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			var solidVictim = solidPly ?? solidBridge?.OwnerPlayer;
			if ( !solidVictim.IsValid() || (solidVictim == p.ShooterPlayer && ricCount == 0) )
				return;
		}

		hitSomething = true;
		usedDist = tr.Distance;
		int audioBudget = 2;
		var outcome = ResolveImpact(
			scene, tr, start, dir, dmg, force, pen, p, penCount, ricCount, isBlood, isBlankOrFlash: false,
			isPhysBullet: true, physSpeedLen: physSpeedLen, physStartLen: physStartLen, physAirResist: physAirResist, physMassGrams: physMassGrams,
			ref audioBudget,
			out var outPos, out var outDir, out float outDmg, out float outForce, out float outPen,
			out float consumedDist, out var outIgnore, out float outSpeedLen, out var debugHitLabel, out bool hitFlesh );

		{
			var segKind = hitFlesh
				? ZDebugTraceKind.FleshHit
				: ricCount > 0
					? ZDebugTraceKind.Ricochet
					: penCount > 0
						? ZDebugTraceKind.Penetration
						: (p.IsShrapnel ? ZDebugTraceKind.Shrapnel : ZDebugTraceKind.Primary);
			string lbl = !string.IsNullOrEmpty( debugHitLabel )
				? (p.IsShrapnel ? $"SHRAP {debugHitLabel}" : debugHitLabel)
				: outcome == HitOutcome.Ricochet ? "RICOCHET" : outcome == HitOutcome.Penetrate ? "WALL PEN" : "";
			ZHostDebugOverlay.EmitHostBulletTrace( scene, start, segEnd, p.Origin, segKind, lbl, !p.IsShrapnel && penCount == 0 && ricCount == 0 && start.DistanceSquared( p.Origin ) < 400f );
		}

		usedDist += consumedDist;

		if ( outcome == HitOutcome.Ricochet )
		{
			ricocheted = true;
			nextPos = outPos;
			nextDir = outDir;
			nextDmg = outDmg;
			nextForce = outForce;
			nextPen = outPen;
			nextSpeedLen = outSpeedLen;
			nextExtraIgnore = null;
			return;
		}

		if ( outcome == HitOutcome.Penetrate )
		{
			penetrated = true;
			nextPos = outPos;
			nextDir = outDir;
			nextDmg = outDmg;
			nextForce = outForce;
			nextPen = outPen;
			nextSpeedLen = outSpeedLen;
			nextExtraIgnore = outIgnore;
			return;
		}

		stop = true;
	}
}

/// <summary>
/// Faithful hg.PhysBullet projectile simulation (speed = SpeedMeters * 52.5 hu/s, gravity = -600 hu/s^2,
/// per-ammo quadratic drag AirResistMul / 5, up to 4 hops/tick with CalcVelocityLostInMaterial &amp; +-15 deg ricochet scatter).
/// Used by AGS-30, crossbow, bow, and optionally all guns when hg_phys_bullets is enabled.

public sealed partial class ZPhysBullet
{
	private Vector3 _vel;
	private float _startLen;
	private float _traveled;
	private float _maxDist = 56756f;
	private float _maxLife = 5f;
	private float _airResist = 0.00002f;
	private float _massGrams = 8f;
	private ZBulletParams _params;
	private float _dmg;
	private float _force;
	private float _pen;
	private int _penCount;
	private int _ricCount;
	private bool _isBlood;
	private bool _distantCrackSent;
	private Vector3 _spawnOrigin;
	private Vector3 _lastTracerPos;
	private float _lastTracerAt;
	private float _born;
	private GameObject _extraIgnore;
	private HashSet<Guid> _suppressed;

	public static void Spawn( Scene scene, Vector3 origin, Vector3 dir, ZBulletParams p, float maxDist = 56756f, bool isBlood = false, float initialAdvanceSec = 0f )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;

		bool slowVisual = p.IsExplosive || p.WeaponId is "weapon_ags_30_handheld" or "weapon_hg_crossbow" or "weapon_hg_bow";
		var go = new GameObject( true, "ZPhysBullet" );
		go.Tags.Add( "effect" );
		go.Tags.Add( "projectile" );
		go.WorldPosition = origin;
		go.WorldRotation = ZBallistics.SafeLookAt( dir );

		ModelRenderer mr = null;
		if ( slowVisual )
			mr = go.AddComponent<ModelRenderer>();

		var b = go.AddComponent<ZPhysBullet>();
		b.ProjectileWeaponId = p.WeaponId ?? "";
		b._hasVisibleModel = slowVisual;
		b._modelApplied = slowVisual;

		// Crossbow uses authentic Armature ammo SpeedMeters (400 m/s); only AGS-30 overrides 55 m/s (sh_ammostuff.lua:2691)
		float speedM = p.WeaponId switch
		{
			"weapon_ags_30_handheld" => 55f,
			"weapon_hg_bow" => p.SpeedMeters > 20f ? p.SpeedMeters : 62f,
			_ => p.SpeedMeters > 40f ? p.SpeedMeters : 320f
		};
		float startLen = speedM * 52.5f * Game.Random.Float( 0.9f, 1.1f );
		var shooterVel = p.ShooterPlayer.IsValid() ? p.ShooterPlayer.GetVelocity() : Vector3.Zero;
		b._vel = dir.Normal * startLen + shooterVel;
		b._startLen = MathF.Max( startLen, 1f );
		b._maxDist = maxDist > 0f ? maxDist : 56756f;
		b._maxLife = (p.IsExplosive || p.WeaponId == "weapon_ags_30_handheld") ? 15f : 5f;
		b._airResist = Math.Clamp( (p.AirResistMul > 0f ? p.AirResistMul : 0.0001f) / 5f, 0.000005f, 0.001f );
		b._massGrams = p.MassGrams > 0f ? p.MassGrams : 8f;
		b._params = p;
		b._dmg = p.Damage;
		b._force = p.Force;
		b._pen = p.Penetration;
		b._isBlood = isBlood;
		b._spawnOrigin = origin;
		b._lastTracerPos = origin;
		b._lastTracerAt = Time.Now;
		b._born = Time.Now;
		b._suppressed = new HashSet<Guid>();

		// NetworkSpawn BEFORE ApplySlowVisualModel so FixMissingMaterials sees isNet == true (#447 #12)
		if ( slowVisual )
		{
			go.NetworkSpawn( true, null );
			ApplySlowVisualModel( go, mr, p.WeaponId );
		}

		// Time-accurate lag-comp catch-up substeps (for BOTH hg_phys_bullets and slowVisual crossbow/bow/AGS-30):
		// simulates flight from shooter's trigger time (Time.Now - initialAdvanceSec) up to live Time.Now
		// against targets at their exact historical snapshot poses along the bullet's flight path.
		if ( initialAdvanceSec >= 0.005f )
		{
			float totalAdv = Math.Clamp( initialAdvanceSec, 0.005f, Math.Clamp( ZConVars.LagCompMax, 0.05f, 0.50f ) );
			float startHist = Time.Now - totalAdv;
			float elapsed = 0f;
			const float subStep = 0.02f;
			int guard = 0;
			while ( elapsed < totalAdv - 0.0005f && guard++ < 24 && b.IsValid && go.IsValid() )
			{
				float dt = MathF.Min( subStep, totalAdv - elapsed );
				float sampleTime = startHist + elapsed + dt * 0.5f;
				float remRewind = MathF.Max( Time.Now - sampleTime, 0.005f );
				b.StepPhysics( dt, sampleTime, remRewind );
				elapsed += dt;
			}
		}
		else if ( !slowVisual )
		{
			b.StepPhysics( 0.02f );
		}
	}

	private void Server_OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		StepPhysics( Time.Delta );
	}

	internal void StepPhysics( float dt, float lagCompSampleTime = 0f, float lagCompRewindSec = 0f )
	{
		if ( !IsValid || !GameObject.IsValid() ) return;
		if ( Time.Now - _born > _maxLife || _traveled >= _maxDist ) { GameObject.Destroy(); return; }
		if ( dt <= 0.0001f ) return;

		// Exact phys_bullets/sh_plugin.lua:360-406: gravity -600 + quadratic drag AirResistMul / 5
		_vel.z -= 600f * dt;
		float spd = _vel.Length;
		if ( spd < 0.01f ) { GameObject.Destroy(); return; }

		float dragLoss = MathF.Min( _airResist * dt * spd * spd, spd );
		float newSpd = spd - dragLoss;
		var dir = _vel / spd;
		_vel = dir * newSpd;

		float remStep = newSpd * dt;
		var curPos = WorldPosition;

		// Up to 4 impact/hop iterations per physics tick (phys_bullets/sh_plugin.lua:617-620)
		for ( int iter = 0; iter < 4 && remStep > 0.5f; iter++ )
		{
			float curSpd = _vel.Length;
			if ( curSpd < 0.01f ) { GameObject.Destroy(); return; }
			dir = _vel / curSpd;

			var segEnd = curPos + dir * remStep;

			ZBallistics.ResolveSingleSegment(
				Scene, curPos, segEnd, dir, _params, _dmg, _force, _pen,
				_penCount, _ricCount, _isBlood, _extraIgnore, _suppressed,
				curSpd, _startLen, _airResist, _massGrams,
				out bool stop, out bool hitSomething, out float usedDist,
				out var nextPos, out var nextDir, out float nextDmg, out float nextForce, out float nextPen, out float nextSpd,
				out bool ric, out bool pen, out var nextIgnore,
				lagCompSampleTime, lagCompRewindSec );

			// Post-hit clipped tracer (never pierces walls #439 #1) & throttled to <=20Hz unless hitting (#451 #14)
			if ( !_hasVisibleModel && !_params.IsTranquilizer )
			{
				var clippedEnd = hitSomething ? (curPos + dir * MathF.Min( usedDist, remStep )) : segEnd;
				bool wantTracer = hitSomething || (Time.Now - _lastTracerAt >= 0.05f);
				if ( wantTracer && _lastTracerPos.DistanceSquared( clippedEnd ) > 16f )
				{
					float span = _lastTracerPos.Distance( clippedEnd );
					ZGameManager.Current?.BroadcastTracer( _lastTracerPos, clippedEnd, MathF.Max( curSpd, 4000f ), Math.Clamp( span * 0.65f, 24f, 150f ) );
					_lastTracerPos = hitSomething ? nextPos : clippedEnd;
					_lastTracerAt = Time.Now;
				}
			}

			_traveled += usedDist;
			if ( !_distantCrackSent && _traveled > 5000f && !_params.IsShrapnel && !_params.IsRubber && !_params.IsTranquilizer && _params.SpeedMeters > 340f )
			{
				_distantCrackSent = true;
				ZBallisticsAudioHub.GetOrCreate( Scene )?.BroadcastDistantCrackRpc( _spawnOrigin + (segEnd - _spawnOrigin) * 0.35f );
			}

			if ( stop ) { GameObject.Destroy(); return; }

			if ( !hitSomething )
			{
				curPos = segEnd;
				break;
			}

			remStep = MathF.Max( remStep - usedDist, 0f );
			if ( ric && (_penCount + _ricCount) < 6 )
			{
				_ricCount++;
				_vel = nextDir * MathF.Max( nextSpd, 100f );
				_dmg = nextDmg;
				_force = nextForce;
				_pen = nextPen;
				_extraIgnore = null;
				curPos = nextPos;
			}
			else if ( pen && (_penCount + _ricCount) < 6 )
			{
				_penCount++;
				_vel = nextDir * MathF.Max( nextSpd, 100f );
				_dmg = nextDmg;
				_force = nextForce;
				_pen = nextPen;
				_extraIgnore = nextIgnore;
				curPos = nextPos;
			}
			else
			{
				GameObject.Destroy();
				return;
			}
		}

		WorldPosition = curPos;
		if ( _hasVisibleModel && _vel.LengthSquared > 1f )
			WorldRotation = ZBallistics.SafeLookAt( _vel.Normal );
	}
}

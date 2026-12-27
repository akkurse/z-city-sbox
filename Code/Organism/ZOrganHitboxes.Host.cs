namespace ZCity;

public readonly struct ZOrganBoxDef
{
	public readonly string Key;
	public readonly string Label;
	public readonly float BoneDensity;
	public readonly Vector3 LocalPos;
	public readonly Angles LocalAng;
	public readonly Vector3 HalfSize;
	public readonly Color Color;
	public readonly bool IsBone;
	public readonly bool IsArtery;
	public readonly bool IsVital;

	public ZOrganBoxDef(
		string key,
		string label,
		float boneDensity,
		Vector3 localPos,
		Angles localAng,
		Vector3 halfSize,
		Color color,
		bool isBone = false,
		bool isArtery = false,
		bool isVital = false )
	{
		Key = key;
		Label = label;
		BoneDensity = boneDensity;
		LocalPos = localPos;
		LocalAng = localAng;
		HalfSize = halfSize;
		Color = color;
		IsBone = isBone;
		IsArtery = isArtery;
		IsVital = isVital;
	}
}

public readonly struct ZOrganBoneGroup
{
	public readonly string ValveBone;
	public readonly string HumanFallbackBone;
	public readonly ZHitGroup Region;
	public readonly ZOrganBoxDef[] Boxes;

	public ZOrganBoneGroup( string valveBone, string humanFallbackBone, ZHitGroup region, ZOrganBoxDef[] boxes )
	{
		ValveBone = valveBone;
		HumanFallbackBone = humanFallbackBone;
		Region = region;
		Boxes = boxes;
	}
}

public readonly struct ZOrganRayHit
{
	public readonly ZOrganBoxDef Box;
	public readonly ZHitGroup Region;
	public readonly float Distance;
	public readonly Vector3 HitPosition;

	public ZOrganRayHit( ZOrganBoxDef box, ZHitGroup region, float distance, Vector3 hitPosition )
	{
		Box = box;
		Region = region;
		Distance = distance;
		HitPosition = hitPosition;
	}
}

/// <summary>
/// Exact 1:1 port of Z-City's sh_hitboxorgans_manual.lua (Male &amp; Female anatomical OBB organ hitboxes)
/// plus analytical ray-vs-OBB intersection shared between damage calculation and the host/admin 3D debugger.
/// </summary>
public static class ZOrganHitboxes
{
	private static readonly Color ColBone = new( 0f, 1f, 0f, 0.9f );
	private static readonly Color ColSpine = new( 0f, 0.55f, 0f, 0.9f );
	private static readonly Color ColBrain = new( 1f, 0f, 1f, 0.95f );
	private static readonly Color ColHeart = new( 0.95f, 0.08f, 0.08f, 0.95f );
	private static readonly Color ColArtery = new( 1f, 0.15f, 0.15f, 0.95f );
	private static readonly Color ColLung = new( 0f, 1f, 1f, 0.9f );
	private static readonly Color ColTrachea = new( 0f, 0.5f, 1f, 0.9f );
	private static readonly Color ColLiver = new( 0.62f, 0.25f, 0.02f, 0.9f );
	private static readonly Color ColStomach = new( 1f, 0.5f, 0f, 0.9f );
	private static readonly Color ColIntestines = new( 0.98f, 0.47f, 0.47f, 0.9f );

	private const float BoneDense = 0.5f;
	private const float SpineDense = 0.25f;

	private static readonly ZOrganBoxDef[] SpineBoxes =
	[
		new( "liver",   "Liver",   0f, new Vector3( 4f, 3f, -2.5f ), Angles.Zero, new Vector3( 2f, 2f, 3.5f ), ColLiver, isVital: true ),
		new( "stomach", "Stomach", 0f, new Vector3( 3f, 2f,  2.0f ), Angles.Zero, new Vector3( 2.5f, 2f, 3f ), ColStomach ),
	];

	private static readonly ZOrganBoxDef[] HeadBoxesMale =
	[
		new( "skull", "Skull",      BoneDense, new Vector3( 5.5f, -1.5f, 0f ), Angles.Zero, new Vector3( 2.5f, 4.8f, 3.2f ), ColBone, isBone: true ),
		new( "skull", "Skull Base", BoneDense, new Vector3( 1.0f,  1.5f, 0f ), Angles.Zero, new Vector3( 2.0f, 1.4f, 2.5f ), ColBone, isBone: true ),
		new( "jaw",   "Jaw",        BoneDense, new Vector3( 1.0f, -3.0f, 0f ), Angles.Zero, new Vector3( 2.0f, 3.0f, 2.0f ), ColBone, isBone: true ),
		new( "brain", "Brain",      0f,        new Vector3( 5.4f, -1.5f, 0f ), Angles.Zero, new Vector3( 2.5f, 4.3f, 2.8f ), ColBrain, isVital: true ),
		new( "brain", "Brainstem",  0f,        new Vector3( 1.7f,  0.0f, 0f ), Angles.Zero, new Vector3( 1.6f, 2.1f, 1.7f ), ColBrain, isVital: true ),
	];

	private static readonly ZOrganBoxDef[] HeadBoxesFemale =
	[
		new( "skull", "Skull",      BoneDense, new Vector3( 4.5f,  0.0f, 0f ), Angles.Zero, new Vector3( 2.5f, 4.8f, 3.2f ), ColBone, isBone: true ),
		new( "skull", "Skull Base", BoneDense, new Vector3( 0.0f,  3.0f, 0f ), Angles.Zero, new Vector3( 2.0f, 1.4f, 2.5f ), ColBone, isBone: true ),
		new( "jaw",   "Jaw",        0.05f,     new Vector3( 0.0f, -1.5f, 0f ), Angles.Zero, new Vector3( 2.0f, 3.0f, 2.0f ), ColBone, isBone: true ),
		new( "brain", "Brain",      0f,        new Vector3( 4.4f,  0.0f, 0f ), Angles.Zero, new Vector3( 2.1f, 4.3f, 2.8f ), ColBrain, isVital: true ),
		new( "brain", "Brainstem",  0f,        new Vector3( 0.5f,  2.0f, 0f ), Angles.Zero, new Vector3( 1.6f, 2.1f, 1.7f ), ColBrain, isVital: true ),
	];

	private static readonly ZOrganBoxDef[] NeckBoxesMale =
	[
		new( "spine3",  "Cervical Spine", SpineDense, new Vector3( 1.0f,  1.0f,  0.0f ), Angles.Zero, new Vector3( 2.0f, 0.5f,  0.5f ),  ColSpine, isBone: true, isVital: true ),
		new( "trachea", "Trachea",        0f,         new Vector3( 2.0f, -2.0f,  0.0f ), Angles.Zero, new Vector3( 2.0f, 0.5f,  0.5f ),  ColTrachea ),
		new( "arteria", "Carotid R",      0f,         new Vector3( 3.5f, -2.0f,  2.3f ), Angles.Zero, new Vector3( 2.5f, 0.25f, 0.25f ), ColArtery, isArtery: true, isVital: true ),
		new( "arteria", "Carotid L",      0f,         new Vector3( 3.5f, -2.0f, -2.3f ), Angles.Zero, new Vector3( 2.5f, 0.25f, 0.25f ), ColArtery, isArtery: true, isVital: true ),
	];

	private static readonly ZOrganBoxDef[] NeckBoxesFemale =
	[
		new( "spine3",  "Cervical Spine", SpineDense, new Vector3( 1.0f,  1.0f,  0.0f ), Angles.Zero, new Vector3( 2.0f, 0.5f,  0.5f ),  ColSpine, isBone: true, isVital: true ),
		new( "trachea", "Trachea",        0f,         new Vector3( 2.0f, -2.0f,  0.0f ), Angles.Zero, new Vector3( 2.0f, 0.5f,  0.5f ),  ColTrachea ),
		new( "arteria", "Carotid R",      0f,         new Vector3( 1.5f, -2.0f,  2.3f ), Angles.Zero, new Vector3( 2.5f, 0.25f, 0.25f ), ColArtery, isArtery: true, isVital: true ),
		new( "arteria", "Carotid L",      0f,         new Vector3( 1.5f, -2.0f, -2.3f ), Angles.Zero, new Vector3( 2.5f, 0.25f, 0.25f ), ColArtery, isArtery: true, isVital: true ),
	];

	private static readonly ZOrganBoxDef[] Spine2Boxes =
	[
		new( "spine2",      "Upper Spine",  SpineDense, new Vector3( 4f,  -1.0f,  0.0f ), Angles.Zero, new Vector3( 8f, 0.5f,  0.5f ), ColSpine, isBone: true, isVital: true ),
		new( "spineartery", "Spine Artery", 0f,         new Vector3( 2f,  -1.0f,  1.0f ), Angles.Zero, new Vector3( 6f, 0.4f,  0.4f ), ColArtery, isArtery: true ),
		new( "chest",       "Ribs R",       BoneDense,  new Vector3( 5f,   6.5f, -3.25f ), Angles.Zero, new Vector3( 5f, 0.3f, 2.5f ), ColBone, isBone: true ),
		new( "chest",       "Ribs L",       BoneDense,  new Vector3( 5f,   6.25f, 3.25f ), Angles.Zero, new Vector3( 5f, 0.3f, 2.5f ), ColBone, isBone: true ),
		new( "chest",       "Sternum",      BoneDense,  new Vector3( 6f,   6.25f, 0.0f ),  Angles.Zero, new Vector3( 4f, 0.3f, 0.75f ), ColBone, isBone: true ),
		new( "chest",       "Ribs Side L",  BoneDense,  new Vector3( 4f,   3.0f,  5.5f ),  Angles.Zero, new Vector3( 6f, 4.0f, 0.3f ), ColBone, isBone: true ),
		new( "chest",       "Ribs Side R",  BoneDense,  new Vector3( 4f,   3.0f, -6.2f ),  Angles.Zero, new Vector3( 6f, 4.0f, 0.3f ), ColBone, isBone: true ),
		new( "chest",       "Ribs Back",    BoneDense,  new Vector3( 4f,  -1.0f,  0.0f ),  Angles.Zero, new Vector3( 6f, 0.3f, 6.0f ), ColBone, isBone: true ),
		new( "lungsR",      "Lung R",       0f,         new Vector3( 4f,   3.0f, -3.0f ),  Angles.Zero, new Vector3( 4f, 2.0f, 2.0f ), ColLung, isVital: true ),
		new( "lungsL",      "Lung L",       0f,         new Vector3( 4f,   3.0f,  3.0f ),  Angles.Zero, new Vector3( 4f, 2.0f, 2.0f ), ColLung, isVital: true ),
		new( "trachea",     "Trachea",      0f,         new Vector3( 6f,   3.0f,  0.0f ),  Angles.Zero, new Vector3( 6f, 0.75f, 0.75f ), ColTrachea ),
		new( "heart",       "Heart",        0f,         new Vector3( 1f,   2.0f,  1.0f ),  Angles.Zero, new Vector3( 1.5f, 1.5f, 1.5f ), ColHeart, isVital: true ),
	];

	private static readonly ZOrganBoxDef[] PelvisBoxes =
	[
		new( "spine1",      "Lower Spine",  SpineDense, new Vector3(  0.0f, 2f, -5.0f ), Angles.Zero, new Vector3( 0.5f, 5.0f, 0.5f ), ColSpine, isBone: true ),
		new( "spineartery", "Spine Artery", 0f,         new Vector3(  1.0f, 2f, -5.0f ), Angles.Zero, new Vector3( 0.4f, 5.0f, 0.4f ), ColArtery, isArtery: true ),
		new( "pelvis",      "Pelvis BackR", BoneDense,  new Vector3( -4.0f, 1f, -4.0f ), Angles.Zero, new Vector3( 3.0f, 4.0f, 0.5f ), ColBone, isBone: true ),
		new( "pelvis",      "Pelvis BackL", BoneDense,  new Vector3(  4.0f, 1f, -4.0f ), Angles.Zero, new Vector3( 3.0f, 4.0f, 0.5f ), ColBone, isBone: true ),
		new( "pelvis",      "Pelvis L",     BoneDense,  new Vector3(  6.5f, 1f, -0.5f ), Angles.Zero, new Vector3( 0.5f, 3.0f, 3.5f ), ColBone, isBone: true ),
		new( "pelvis",      "Pelvis R",     BoneDense,  new Vector3( -6.5f, 1f, -0.5f ), Angles.Zero, new Vector3( 0.5f, 3.0f, 3.5f ), ColBone, isBone: true ),
		new( "intestines",  "Intestines",   0f,         new Vector3(  0.0f, 2f,  0.0f ), Angles.Zero, new Vector3( 5.0f, 3.5f, 3.0f ), ColIntestines ),
	];

	private static readonly ZOrganBoxDef[] LArmUpBoxes =
	[
		new( "larmup",     "L UpperArm",   BoneDense, new Vector3( 6f, 0f,  0f ), Angles.Zero, new Vector3( 6f, 0.8f, 0.8f ), ColBone, isBone: true ),
		new( "larmartery", "L Arm Artery", 0f,        new Vector3( 6f, 0f, -1f ), Angles.Zero, new Vector3( 6f, 0.1f, 0.1f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] RArmUpBoxes =
	[
		new( "rarmup",     "R UpperArm",   BoneDense, new Vector3( 6f, 0f, 0f ), Angles.Zero, new Vector3( 6f, 0.8f, 0.8f ), ColBone, isBone: true ),
		new( "rarmartery", "R Arm Artery", 0f,        new Vector3( 6f, 0f, 1f ), Angles.Zero, new Vector3( 6f, 0.1f, 0.1f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] LArmDownBoxes =
	[
		new( "larmdown",   "L Forearm",    BoneDense, new Vector3( 6f, -1.0f, 0f ), new Angles( 0f,  5f, 0f ), new Vector3( 6f, 0.5f, 0.5f ), ColBone, isBone: true ),
		new( "larmdown",   "L Forearm",    BoneDense, new Vector3( 6f,  1.0f, 0f ), new Angles( 0f, -5f, 0f ), new Vector3( 6f, 0.5f, 0.5f ), ColBone, isBone: true ),
		new( "larmartery", "L Arm Artery", 0f,        new Vector3( 6f, -0.8f, 0f ), Angles.Zero,               new Vector3( 6f, 0.1f, 0.1f ), ColArtery, isArtery: true ),
		new( "larmartery", "L Arm Artery", 0f,        new Vector3( 6f,  0.8f, 0f ), Angles.Zero,               new Vector3( 6f, 0.1f, 0.1f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] RArmDownBoxes =
	[
		new( "rarmdown",   "R Forearm",    BoneDense, new Vector3( 6f, -1.0f, 0f ), new Angles( 0f,  5f, 0f ), new Vector3( 6f, 0.5f, 0.5f ), ColBone, isBone: true ),
		new( "rarmdown",   "R Forearm",    BoneDense, new Vector3( 6f,  1.0f, 0f ), new Angles( 0f, -5f, 0f ), new Vector3( 6f, 0.5f, 0.5f ), ColBone, isBone: true ),
		new( "rarmartery", "R Arm Artery", 0f,        new Vector3( 6f, -0.8f, 0f ), Angles.Zero,               new Vector3( 6f, 0.1f, 0.1f ), ColArtery, isArtery: true ),
		new( "rarmartery", "R Arm Artery", 0f,        new Vector3( 6f,  0.8f, 0f ), Angles.Zero,               new Vector3( 6f, 0.1f, 0.1f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] LThighBoxes =
	[
		new( "llegup",     "L Thigh",      BoneDense, new Vector3( 9f, 0f,  0f ), Angles.Zero, new Vector3( 9f, 1.5f, 1.5f ), ColBone, isBone: true ),
		new( "llegartery", "L Leg Artery", 0f,        new Vector3( 9f, 2f, -1f ), Angles.Zero, new Vector3( 9f, 0.2f, 0.2f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] RThighBoxes =
	[
		new( "rlegup",     "R Thigh",      BoneDense, new Vector3( 9f, 0f, 0f ), Angles.Zero, new Vector3( 9f, 1.5f, 1.5f ), ColBone, isBone: true ),
		new( "rlegartery", "R Leg Artery", 0f,        new Vector3( 9f, 2f, 1f ), Angles.Zero, new Vector3( 9f, 0.2f, 0.2f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] LCalfBoxes =
	[
		new( "llegdown",   "L Calf",       BoneDense, new Vector3( 8f, 0f,  0f ), Angles.Zero, new Vector3( 8f, 1.5f, 1.5f ), ColBone, isBone: true ),
		new( "llegartery", "L Leg Artery", 0f,        new Vector3( 6f, 2f, -1f ), Angles.Zero, new Vector3( 6f, 0.2f, 0.2f ), ColArtery, isArtery: true ),
	];

	private static readonly ZOrganBoxDef[] RCalfBoxes =
	[
		new( "rlegdown",   "R Calf",       BoneDense, new Vector3( 8f, 0f, 0f ), Angles.Zero, new Vector3( 8f, 1.5f, 1.5f ), ColBone, isBone: true ),
		new( "rlegartery", "R Leg Artery", 0f,        new Vector3( 6f, 2f, 1f ), Angles.Zero, new Vector3( 6f, 0.2f, 0.2f ), ColArtery, isArtery: true ),
	];

	public static readonly ZOrganBoneGroup[] MaleGroups =
	[
		new( "ValveBiped.Bip01_Head1",      "head",        ZHitGroup.Head,     HeadBoxesMale ),
		new( "ValveBiped.Bip01_Neck1",      "neck_0",      ZHitGroup.Neck,     NeckBoxesMale ),
		new( "ValveBiped.Bip01_Spine2",     "spine_2",     ZHitGroup.Chest,    Spine2Boxes ),
		new( "ValveBiped.Bip01_Spine",      "spine_0",     ZHitGroup.Stomach,  SpineBoxes ),
		new( "ValveBiped.Bip01_Pelvis",     "pelvis",      ZHitGroup.Pelvis,   PelvisBoxes ),
		new( "ValveBiped.Bip01_L_UpperArm", "arm_upper_L", ZHitGroup.LeftArm,  LArmUpBoxes ),
		new( "ValveBiped.Bip01_R_UpperArm", "arm_upper_R", ZHitGroup.RightArm, RArmUpBoxes ),
		new( "ValveBiped.Bip01_L_Forearm",  "arm_lower_L", ZHitGroup.LeftArm,  LArmDownBoxes ),
		new( "ValveBiped.Bip01_R_Forearm",  "arm_lower_R", ZHitGroup.RightArm, RArmDownBoxes ),
		new( "ValveBiped.Bip01_L_Thigh",    "leg_upper_L", ZHitGroup.LeftLeg,  LThighBoxes ),
		new( "ValveBiped.Bip01_R_Thigh",    "leg_upper_R", ZHitGroup.RightLeg, RThighBoxes ),
		new( "ValveBiped.Bip01_L_Calf",     "leg_lower_L", ZHitGroup.LeftLeg,  LCalfBoxes ),
		new( "ValveBiped.Bip01_R_Calf",     "leg_lower_R", ZHitGroup.RightLeg, RCalfBoxes ),
	];

	public static readonly ZOrganBoneGroup[] FemaleGroups =
	[
		new( "ValveBiped.Bip01_Head1",      "head",        ZHitGroup.Head,     HeadBoxesFemale ),
		new( "ValveBiped.Bip01_Neck1",      "neck_0",      ZHitGroup.Neck,     NeckBoxesFemale ),
		new( "ValveBiped.Bip01_Spine2",     "spine_2",     ZHitGroup.Chest,    Spine2Boxes ),
		new( "ValveBiped.Bip01_Spine",      "spine_0",     ZHitGroup.Stomach,  SpineBoxes ),
		new( "ValveBiped.Bip01_Pelvis",     "pelvis",      ZHitGroup.Pelvis,   PelvisBoxes ),
		new( "ValveBiped.Bip01_L_UpperArm", "arm_upper_L", ZHitGroup.LeftArm,  LArmUpBoxes ),
		new( "ValveBiped.Bip01_R_UpperArm", "arm_upper_R", ZHitGroup.RightArm, RArmUpBoxes ),
		new( "ValveBiped.Bip01_L_Forearm",  "arm_lower_L", ZHitGroup.LeftArm,  LArmDownBoxes ),
		new( "ValveBiped.Bip01_R_Forearm",  "arm_lower_R", ZHitGroup.RightArm, RArmDownBoxes ),
		new( "ValveBiped.Bip01_L_Thigh",    "leg_upper_L", ZHitGroup.LeftLeg,  LThighBoxes ),
		new( "ValveBiped.Bip01_R_Thigh",    "leg_upper_R", ZHitGroup.RightLeg, RThighBoxes ),
		new( "ValveBiped.Bip01_L_Calf",     "leg_lower_L", ZHitGroup.LeftLeg,  LCalfBoxes ),
		new( "ValveBiped.Bip01_R_Calf",     "leg_lower_R", ZHitGroup.RightLeg, RCalfBoxes ),
	];

	public static ZOrganBoneGroup[] GetGroups( bool isFemale ) => isFemale ? FemaleGroups : MaleGroups;

	public static bool IsRegionAmputated( ZOrganism org, ZHitGroup region )
	{
		if ( !org.IsValid() ) return false;
		return region switch
		{
			ZHitGroup.Head => org.HeadAmputated,
			ZHitGroup.LeftArm => org.LArmAmputated,
			ZHitGroup.RightArm => org.RArmAmputated,
			ZHitGroup.LeftLeg => org.LLegAmputated,
			ZHitGroup.RightLeg => org.RLegAmputated,
			_ => false
		};
	}

	public static bool IsCorpseRegionAmputated( ZCorpse corpse, ZHitGroup region )
	{
		if ( !corpse.IsValid() ) return false;
		return region switch
		{
			ZHitGroup.Head => corpse.HeadExploded,
			ZHitGroup.LeftArm => corpse.AmpLArm,
			ZHitGroup.RightArm => corpse.AmpRArm,
			ZHitGroup.LeftLeg => corpse.AmpLLeg,
			ZHitGroup.RightLeg => corpse.AmpRLeg,
			_ => false
		};
	}

	public static Transform ComputeBoxWorldTransform( in Transform boneWorld, in ZOrganBoxDef def )
	{
		var rot = boneWorld.Rotation;
		var worldPos = boneWorld.Position + rot * def.LocalPos;
		var worldRot = (def.LocalAng == Angles.Zero) ? rot : (rot * def.LocalAng.ToRotation());
		return new Transform( worldPos, worldRot, 1f );
	}

	/// <summary>
	/// Exact analytical slab ray-vs-OBB test in box-local coordinates.
	/// Returns true when the segment [0, maxDist] along rayDir intersects [-half, +half].
	/// </summary>
	public static bool IntersectRayOBB(
		Vector3 rayOrigin,
		Vector3 rayDir,
		in Transform boxWorld,
		Vector3 halfExtents,
		float maxDist,
		out float tHit )
	{
		tHit = 0f;
		var invRot = boxWorld.Rotation.Inverse;
		var localOrig = invRot * (rayOrigin - boxWorld.Position);
		var localDir = invRot * rayDir;

		float tMin = 0f;
		float tMax = maxDist;

		if ( !SlabAxis( localOrig.x, localDir.x, halfExtents.x, ref tMin, ref tMax ) ) return false;
		if ( !SlabAxis( localOrig.y, localDir.y, halfExtents.y, ref tMin, ref tMax ) ) return false;
		if ( !SlabAxis( localOrig.z, localDir.z, halfExtents.z, ref tMin, ref tMax ) ) return false;

		tHit = tMin;
		return true;
	}

	private static bool SlabAxis( float orig, float dir, float half, ref float tMin, ref float tMax )
	{
		if ( MathF.Abs( dir ) < 1e-6f )
			return orig >= -half && orig <= half;

		float inv = 1f / dir;
		float t1 = (-half - orig) * inv;
		float t2 = (half - orig) * inv;
		if ( t1 > t2 ) (t1, t2) = (t2, t1);

		if ( t1 > tMin ) tMin = t1;
		if ( t2 < tMax ) tMax = t2;
		return tMin <= tMax;
	}

	/// <summary>
	/// Traces a ray starting 8 HU behind impactPos through all anatomical organ OBBs of a living or faked player.
	/// Results are sorted nearest-first so exterior bones (skull, ribs, pelvis) precede interior organs (brain, heart, lungs).
	/// </summary>
	public static int TraceOrganBoxes(
		ZPlayer ply,
		Vector3 impactPos,
		Vector3 direction,
		float maxDepth,
		List<ZOrganRayHit> hits,
		float boxPad = 0f )
	{
		hits.Clear();
		if ( !ply.IsValid() || direction.LengthSquared < 1e-6f ) return 0;

		var dir = direction.Normal;
		const float backOff = 8f;
		var rayOrigin = impactPos - dir * backOff;
		float rayLen = Math.Clamp( maxDepth, 6f, 44f ) + backOff;

		var groups = GetGroups( ply.IsFemaleModel );
		var org = ply.Organism;

		for ( int g = 0; g < groups.Length; g++ )
		{
			var grp = groups[g];
			if ( IsRegionAmputated( org, grp.Region ) ) continue;

			Transform boneTx;
			bool isValve;
			if ( ZBallistics.TryGetActiveRewoundBone( ply, g, out boneTx ) )
			{
				isValve = true;
			}
			else if ( !ply.TryGetBoneWorld( grp.ValveBone, out boneTx, out isValve ) )
			{
				if ( !ply.TryGetBoneWorld( grp.HumanFallbackBone, out boneTx, out isValve ) )
					continue;
			}
			if ( !isValve ) continue; // ValveBiped organ offsets only match ValveBiped bone axes

			var boxes = grp.Boxes;
			for ( int b = 0; b < boxes.Length; b++ )
			{
				var def = boxes[b];
				var boxWorld = ComputeBoxWorldTransform( boneTx, def );
				var extents = boxPad > 0f ? (def.HalfSize + new Vector3( boxPad, boxPad, boxPad )) : def.HalfSize;
				if ( IntersectRayOBB( rayOrigin, dir, boxWorld, extents, rayLen, out float t ) )
				{
					hits.Add( new ZOrganRayHit( def, grp.Region, t, rayOrigin + dir * t ) );
				}
			}
		}

		if ( hits.Count > 1 )
			hits.Sort( static ( a, b ) => a.Distance.CompareTo( b.Distance ) );

		return hits.Count;
	}

	public static bool TryGetCorpseBoneWorld( ZCorpse corpse, string valveBone, out Transform tx )
	{
		tx = global::Transform.Zero;
		if ( !corpse.IsValid() || !corpse.IsValveModel || !corpse.Renderer.IsValid() ) return false;

		var bo = ZBoneUtil.GetBoneObject( corpse.Renderer, valveBone );
		if ( bo.IsValid() && float.IsFinite( bo.WorldPosition.x ) && float.IsFinite( bo.WorldRotation.w ) )
		{
			tx = bo.WorldTransform.WithScale( 1f );
			return true;
		}
		if ( ZBoneUtil.TryGetBoneTransform( corpse.Renderer, valveBone, out var btx )
			&& float.IsFinite( btx.Position.x ) && float.IsFinite( btx.Rotation.w ) )
		{
			tx = btx.WithScale( 1f );
			return true;
		}
		return false;
	}
}

public sealed partial class ZHostDebugOverlay
{
	/// <summary>
	/// Host-side entry point: records locally if Host has debug on, and broadcasts ONLY when a remote admin is watching.
	/// </summary>
	public static void EmitHostBulletTrace(
		Scene scene,
		Vector3 start,
		Vector3 end,
		Vector3 muzzleOrigin,
		ZDebugTraceKind kind,
		string label = "",
		bool showMuzzle = false )
	{
		if ( !Networking.IsHost ) return;
		bool hostWatching = !Application.IsDedicatedServer && ZConVars.DebugBallistics && ZGameManager.IsAdminUiAllowed();
		bool remoteWatching = ZGameManager.Current.IsValid() && ZGameManager.Current.HasRemoteBallisticsDebugWatcher;
		if ( !hostWatching && !remoteWatching ) return;

		if ( remoteWatching )
		{
			ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastAdminDebugTraceRpc( start, end, muzzleOrigin, (int)kind, label ?? "", showMuzzle );
		}
		else if ( hostWatching )
		{
			RecordLocalTrace( start, end, muzzleOrigin, kind, label, showMuzzle );
		}
	}

	public static void EmitHostLagCompGhost(
		Scene scene,
		Vector3 center,
		Vector3 halfSize,
		Rotation rot,
		Vector3 headPos,
		float headRadius,
		Vector3 livePos,
		float rewindMs,
		string label = "" )
	{
		if ( !Networking.IsHost ) return;
		bool hostWatching = !Application.IsDedicatedServer && ZConVars.DebugBallistics && ZGameManager.IsAdminUiAllowed();
		bool remoteWatching = ZGameManager.Current.IsValid() && ZGameManager.Current.HasRemoteBallisticsDebugWatcher;
		if ( !hostWatching && !remoteWatching ) return;

		if ( remoteWatching )
		{
			ZBallisticsAudioHub.GetOrCreate( scene )?.BroadcastAdminLagCompGhostRpc( center, halfSize, rot, headPos, headRadius, livePos, rewindMs, label ?? "" );
		}
		else if ( hostWatching )
		{
			RecordLocalLagCompGhost( center, halfSize, rot, headPos, headRadius, livePos, rewindMs, label );
		}
	}

	private void DrawAllOrganHitboxes( Vector3 camPos )
	{
		var localPly = ZPlayer.Local;
		bool localThirdPerson = ZConVars.ThirdPerson || ZConVars.GoProMode
			|| (localPly.IsValid() && localPly.Fake?.IsFaked == true && !ZConVars.FirstPersonRagdoll);

		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var ply = players[i];
			if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) continue;
			if ( ply == localPly && !localThirdPerson ) continue;

			Vector3 plyPos = ply.Fake?.IsFaked == true && ply.Fake.RagdollObject.IsValid()
				? ply.Fake.RagdollObject.WorldPosition
				: ply.WorldPosition;
			float distSq = camPos.DistanceSquared( plyPos );
			if ( distSq > 1400f * 1400f ) continue;

			bool showLabels = distSq < 260f * 260f;
			var groups = ZOrganHitboxes.GetGroups( ply.IsFemaleModel );
			var org = ply.Organism;

			for ( int g = 0; g < groups.Length; g++ )
			{
				var grp = groups[g];
				if ( ZOrganHitboxes.IsRegionAmputated( org, grp.Region ) ) continue;
				if ( !ply.TryGetBoneWorld( grp.ValveBone, out var boneTx, out bool isValve ) || !isValve )
					continue;

				var boxes = grp.Boxes;
				for ( int b = 0; b < boxes.Length; b++ )
				{
					var def = boxes[b];
					var boxWorld = ZOrganHitboxes.ComputeBoxWorldTransform( boneTx, def );
					Color col = GetDamagedOrganColor( org, def );
					DebugOverlay.Box( new BBox( -def.HalfSize, def.HalfSize ), col, 0f, boxWorld, overlay: true );

					if ( showLabels && def.IsVital && (def.Key is "brain" or "heart" or "lungsL" or "lungsR" or "liver" || def.Label == "Brain") )
					{
						if ( def.Label == "Brainstem" ) continue;
						float dmgPct = GetOrganDamageFrac( org, def.Key );
						string txt = dmgPct > 0.01f ? $"{def.Label.ToUpper()} {(int)(dmgPct * 100f)}%" : def.Label.ToUpper();
						DebugOverlay.Text( boxWorld.Position, txt, 9f, TextFlag.Center, col, 0f, overlay: true );
					}
				}
			}
		}

		// Also visualize organ hitboxes on corpses within 1000 HU
		var corpses = ZCorpse.GetAllInScene( Scene );
		for ( int i = 0; i < corpses.Count; i++ )
		{
			var corpse = corpses[i];
			if ( !corpse.IsValid() || !corpse.IsValveModel ) continue;
			float distSq = camPos.DistanceSquared( corpse.GetCenter() );
			if ( distSq > 1000f * 1000f ) continue;

			var groups = ZOrganHitboxes.GetGroups( corpse.IsFemale );
			for ( int g = 0; g < groups.Length; g++ )
			{
				var grp = groups[g];
				if ( ZOrganHitboxes.IsCorpseRegionAmputated( corpse, grp.Region ) ) continue;
				if ( !ZOrganHitboxes.TryGetCorpseBoneWorld( corpse, grp.ValveBone, out var boneTx ) ) continue;

				var boxes = grp.Boxes;
				for ( int b = 0; b < boxes.Length; b++ )
				{
					var def = boxes[b];
					var boxWorld = ZOrganHitboxes.ComputeBoxWorldTransform( boneTx, def );
					var c = def.Color.WithAlpha( 0.55f );
					DebugOverlay.Box( new BBox( -def.HalfSize, def.HalfSize ), c, 0f, boxWorld, overlay: true );
				}
			}
		}
	}

	private static float GetOrganDamageFrac( ZOrganism org, string key )
	{
		if ( !org.IsValid() ) return 0f;
		return key switch
		{
			"brain" => org.BrainNorm,
			"skull" => org.Skull,
			"jaw" => org.Jaw,
			"heart" => org.Heart,
			"lungsL" => MathF.Max( org.LungLDamage, org.LungLPuncture ),
			"lungsR" => MathF.Max( org.LungRDamage, org.LungRPuncture ),
			"liver" => org.Liver,
			"stomach" => org.Stomach,
			"intestines" => org.Intestines,
			"chest" => org.Chest,
			"pelvis" => org.Pelvis,
			"spine1" => org.Spine1,
			"spine2" => org.Spine2,
			"spine3" => org.Spine3,
			"arteria" => org.ArteriaNeck ? 1f : 0f,
			"larmartery" => org.LArmArtery ? 1f : 0f,
			"rarmartery" => org.RArmArtery ? 1f : 0f,
			"llegartery" => org.LLegArtery ? 1f : 0f,
			"rlegartery" => org.RLegArtery ? 1f : 0f,
			"larmup" or "larmdown" => org.LArm,
			"rarmup" or "rarmdown" => org.RArm,
			"llegup" or "llegdown" => org.LLeg,
			"rlegup" or "rlegdown" => org.RLeg,
			_ => 0f
		};
	}

	private static Color GetDamagedOrganColor( ZOrganism org, in ZOrganBoxDef def )
	{
		float d = Math.Clamp( GetOrganDamageFrac( org, def.Key ), 0f, 1f );
		if ( d <= 0.02f ) return def.Color;
		// Pulse brightly toward white/red as the organ sustains damage so hits pop visually
		float pulse = 0.72f + 0.28f * MathF.Sin( Time.Now * 10f );
		var alert = def.IsBone ? new Color( 1f, 0.35f, 0.05f, 1f ) : new Color( 1f, 0.95f, 0.95f, 1f );
		return Color.Lerp( def.Color, alert, Math.Clamp( d * 0.85f * pulse + 0.15f, 0f, 1f ) );
	}
}

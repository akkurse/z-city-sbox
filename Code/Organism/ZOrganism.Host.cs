using Sandbox.Audio;
using Sandbox.Movement;

namespace ZCity;

public sealed class ZWound
{
	public float Size;
	public string BoneName;
	public Vector3 LocalOffset;
	public Vector3 LocalDir;
	public float LastBleed;
	public bool IsArterial;
	public string ArteryKey; // arteria, rarmartery, larmartery, rlegartery, llegartery
	public Vector3 SpurtDir;
}

public struct ZDamageRequest
{
	public float Amount;
	public ZDamageType Type;
	public Vector3 Position;
	public Vector3 Origin;
	public Vector3 Force;
	public Vector3 Direction;
	public string BoneName;
	public ZHitGroup HitGroup;
	public GameObject Attacker;
	public GameObject Weapon;
	public string WeaponId;
	public float Penetration;
	public float Diameter;
	public float MaxPenLen;
	public float ShockMul;
	public float BleedMul;
	public float PainMul;
	public float ImmobilizationMul;
	public float BreakBoneMul;
	public bool IsRubber;
	public bool IsTranquilizer;
	public bool IsCurarePoisoned;
	public bool FromBack;
	public float BlastDistance;
}

/// <summary>
/// Faithful 10 Hz s&box port of Z-City's anatomical organism simulation
/// (lua/homigrad/organism/tier_1/sv_organism.lua and modules/*).
/// </summary>
public sealed partial class ZOrganism
{
	public float WantToVomit;
	public float BleedingMul = 1f;
	public List<ZWound> Wounds { get; } = new();
	public List<ZWound> ArterialWounds { get; } = new();
	public float CORegen;
	public float LastCOBreathe = -100f;
	public bool Choking;
	public float LosingOxy;
	public float HeartStopTime;
	public float LastHeartbeatTime;
	public float ShockTurn = 10f;
	public float PainLessen;
	public float AdrenalineStorage = 5f;
	public float NextAdrenalineRegen;
	public float StaminaSub;
	public float StaminaSubAdd;
	public float StaminaExhaustMul = 1f;
	public float MoveMaxSpeed { get; set; } = 0f;
	public float HeatBuff = 30f;
	public float NeededTemp = 36.7f;
	private float _regenHpAccum;
	private float _nextHungerPain;
	private float _nextStomachPain;
	private float _nextTempTick;
	private float _nextHpRegen;
	private float _nextTempPain;
	private float _nextHeatVomit;
	public float FearAdd;
	private float _berserkStartTime;
	public float Poison1Start; // Tetrodotoxin
	public bool Poison1Warned;
	public float Poison2Start; // VX
	public bool Poison2Warned;
	public float Poison3Start; // HCN
	public bool Poison3Warned;
	public float Poison4Start; // Curare
	public bool Poison4Warned;
	public float PoisonKcnStart;
	public float PoisonKcnPotency;
	public bool CookCyanideWarned;
	private float _nextKcnMoan;
	public string LastDeathCause = "Unknown";
	public GameObject LastAttacker;
	public string LastAttackerWeapon;
	public Vector3 LastHitForce;
	private readonly Dictionary<ZHitGroup, (float Amount, float LastTime, float AccumMul)> _dmgStack = new();
	private readonly Dictionary<Guid, float> _opioidInjectedByUser = new();
	private Vector3 _forceAccum;
	private float _forceAccumTime;
	public int DislocationTries;
	public float NextDislocationTry;
	private float _unconEnteredAt;
	private float _nextTick;
	private float _nextBloodDrip;
	private float _nextDefibRoll;
	private float _nextSeizureRoll;
	private float _seizureUntil;
	private float _nextAgonalBreath;
	private float _nextFreezeVocal;
	private float _nextColdEvent;
	private float _nextRandomEvent;
	private float _nextBurnVocal;
	private float _nextBerserkLaugh;
	private float _pendingHeatVomitAt;
	private float _nextBreathCue;
	private bool _wasHoldingBreath;
	private bool _isHeadSubmerged;
	private bool _spawnedBrainChunks;

	// Mounted authentic Z-City organism/medical/impact sound tables
	private static readonly string[] FemalePains =
	[
		"mount://gmod/sound/zcitysnd/female/pain_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/pain_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/pain_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/pain_4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/pain_5.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/pain_6.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/pain_7.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/pain_8.mp3.vsnd"
	];
	private static readonly string[] FemaleCoughs =
	[
		"mount://gmod/sound/zcitysnd/female/cough_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/cough_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/cough_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/cough_4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/cough_5.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/cough_6.mp3.vsnd"
	];
	private static readonly string[] MaleBloodCoughs =
	[
		"mount://gmod/sound/zcitysnd/real_sonar/male_cough1.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/male_cough2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/real_sonar/male_cough3.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/male_cough4.mp3.vsnd"
	];
	private static readonly string[] FemaleBloodCoughs =
	[
		"mount://gmod/sound/zcitysnd/real_sonar/female_cough1.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/female_cough2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/real_sonar/female_cough3.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/female_cough4.mp3.vsnd"
	];
	private static readonly string[] MaleWheezes =
	[
		"mount://gmod/sound/zcitysnd/real_sonar/male_wheeze1.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/male_wheeze2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/real_sonar/male_wheeze3.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/male_wheeze4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/real_sonar/male_wheeze5.mp3.vsnd"
	];
	private static readonly string[] FemaleWheezes =
	[
		"mount://gmod/sound/zcitysnd/real_sonar/female_wheeze1.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/female_wheeze2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/real_sonar/female_wheeze3.mp3.vsnd", "mount://gmod/sound/zcitysnd/real_sonar/female_wheeze4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/real_sonar/female_wheeze5.mp3.vsnd"
	];
	// Verified HL2 drowning pool (matches ZGModContent VocalHl2Drowns preload; real_sonar/*_drown*.mp3 are not in mounted GMAs)
	private static readonly string[] DrownSounds =
	[
		"mount://gmod/sound/player/pl_drown1.wav.vsnd", "mount://gmod/sound/player/pl_drown2.wav.vsnd",
		"mount://gmod/sound/player/pl_drown3.wav.vsnd"
	];
	private static readonly string[] MaleSneezes =
	[
		"mount://gmod/sound/zcitysnd/male/sneez_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/sneez_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/sneez_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/sneez_4.mp3.vsnd"
	];
	private static readonly string[] FemaleSneezes =
	[
		"mount://gmod/sound/zcitysnd/female/sneez_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/sneez_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/sneez_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/sneez_4.mp3.vsnd"
	];
	private static readonly string[] MaleFreezing =
	[
		"mount://gmod/sound/zcitysnd/male/freezing_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/freezing_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/freezing_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/freezing_4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/freezing_5.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/freezing_6.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/freezing_7.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/freezing_8.mp3.vsnd"
	];
	private static readonly string[] FemaleFreezing =
	[
		"mount://gmod/sound/zcitysnd/female/freezing_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/freezing_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/freezing_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/freezing_4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/freezing_5.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/freezing_6.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/freezing_7.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/freezing_8.mp3.vsnd"
	];
	private static readonly string[] MaleBurns =
	[
		"mount://gmod/sound/zcitysnd/male/burn/death_burn1.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/burn/death_burn3.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/burn/death_burn5.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn6.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/burn/death_burn7.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn8.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/burn/death_burn9.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn10.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/burn/death_burn11.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn12.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/male/burn/death_burn13.mp3.vsnd", "mount://gmod/sound/zcitysnd/male/burn/death_burn14.mp3.vsnd"
	];
	private static readonly string[] FemaleBurns =
	[
		"mount://gmod/sound/zcitysnd/female/burn/death_burn1.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/burn/death_burn2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/burn/death_burn3.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/burn/death_burn4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/burn/death_burn5.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/burn/death_burn6.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/burn/death_burn7.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/burn/death_burn8.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/female/burn/death_burn9.mp3.vsnd", "mount://gmod/sound/zcitysnd/female/burn/death_burn10.mp3.vsnd"
	];
	private static readonly string[] MaleLaughs =
	[
		"mount://gmod/sound/zbattle/laugh/laugh1.ogg.vsnd", "mount://gmod/sound/zbattle/laugh/laugh2.ogg.vsnd",
		"mount://gmod/sound/zbattle/laugh/laugh3.ogg.vsnd", "mount://gmod/sound/zbattle/laugh/laugh4.ogg.vsnd",
		"mount://gmod/sound/zbattle/laugh/laugh5.ogg.vsnd", "mount://gmod/sound/zbattle/laugh/laugh6.ogg.vsnd",
		"mount://gmod/sound/zbattle/laugh/laugh7.ogg.vsnd"
	];
	private static readonly string[] FemaleLaughs =
	[
		"mount://gmod/sound/zbattle/laugh/f_laugh1.ogg.vsnd", "mount://gmod/sound/zbattle/laugh/f_laugh2.ogg.vsnd",
		"mount://gmod/sound/zbattle/laugh/f_laugh3.ogg.vsnd", "mount://gmod/sound/zbattle/laugh/f_laugh4.ogg.vsnd",
		"mount://gmod/sound/zbattle/laugh/f_laugh5.ogg.vsnd", "mount://gmod/sound/zbattle/laugh/f_laugh6.ogg.vsnd"
	];
	private static readonly string[] HungrySfx =
	[
		"mount://gmod/sound/zcitysnd/uni/hungry_1.mp3.vsnd", "mount://gmod/sound/zcitysnd/uni/hungry_2.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/uni/hungry_3.mp3.vsnd", "mount://gmod/sound/zcitysnd/uni/hungry_4.mp3.vsnd",
		"mount://gmod/sound/zcitysnd/uni/hungry_5.mp3.vsnd", "mount://gmod/sound/zcitysnd/uni/hungry_6.mp3.vsnd"
	];
	private static readonly string[] AgonalBreaths =
	[
		"mount://gmod/sound/breathing/agonalbreathing_1.wav.vsnd", "mount://gmod/sound/breathing/agonalbreathing_2.wav.vsnd",
		"mount://gmod/sound/breathing/agonalbreathing_3.wav.vsnd", "mount://gmod/sound/breathing/agonalbreathing_4.wav.vsnd",
		"mount://gmod/sound/breathing/agonalbreathing_5.wav.vsnd", "mount://gmod/sound/breathing/agonalbreathing_6.wav.vsnd",
		"mount://gmod/sound/breathing/agonalbreathing_7.wav.vsnd", "mount://gmod/sound/breathing/agonalbreathing_8.wav.vsnd",
		"mount://gmod/sound/breathing/agonalbreathing_9.wav.vsnd", "mount://gmod/sound/breathing/agonalbreathing_10.wav.vsnd",
		"mount://gmod/sound/breathing/agonalbreathing_11.wav.vsnd", "mount://gmod/sound/breathing/agonalbreathing_12.wav.vsnd",
		"mount://gmod/sound/breathing/agonalbreathing_13.wav.vsnd"
	];
	private static readonly string[] InhaleMale =
	[
		"mount://gmod/sound/breathing/inhale/male/inhale_01.wav.vsnd", "mount://gmod/sound/breathing/inhale/male/inhale_02.wav.vsnd",
		"mount://gmod/sound/breathing/inhale/male/inhale_03.wav.vsnd", "mount://gmod/sound/breathing/inhale/male/inhale_04.wav.vsnd"
	];
	private static readonly string[] InhaleFemale =
	[
		"mount://gmod/sound/breathing/inhale/female/inhale_01.wav.vsnd", "mount://gmod/sound/breathing/inhale/female/inhale_02.wav.vsnd",
		"mount://gmod/sound/breathing/inhale/female/inhale_03.wav.vsnd", "mount://gmod/sound/breathing/inhale/female/inhale_04.wav.vsnd",
		"mount://gmod/sound/breathing/inhale/female/inhale_05.wav.vsnd"
	];
	private static readonly string[] ExhaleMale =
	[
		"mount://gmod/sound/breathing/exhale/male/exhale_01.wav.vsnd", "mount://gmod/sound/breathing/exhale/male/exhale_02.wav.vsnd",
		"mount://gmod/sound/breathing/exhale/male/exhale_03.wav.vsnd", "mount://gmod/sound/breathing/exhale/male/exhale_04.wav.vsnd",
		"mount://gmod/sound/breathing/exhale/male/exhale_05.wav.vsnd"
	];
	private static readonly string[] ExhaleFemale =
	[
		"mount://gmod/sound/breathing/exhale/female/exhale_01.wav.vsnd", "mount://gmod/sound/breathing/exhale/female/exhale_02.wav.vsnd",
		"mount://gmod/sound/breathing/exhale/female/exhale_03.wav.vsnd", "mount://gmod/sound/breathing/exhale/female/exhale_04.wav.vsnd",
		"mount://gmod/sound/breathing/exhale/female/exhale_05.wav.vsnd"
	];
	private static readonly string[] CombinePains =
	[
		"mount://gmod/sound/npc/combine_soldier/pain1.wav.vsnd", "mount://gmod/sound/npc/combine_soldier/pain2.wav.vsnd",
		"mount://gmod/sound/npc/combine_soldier/pain3.wav.vsnd"
	];
	private static readonly string[] MetrocopPains =
	[
		"mount://gmod/sound/npc/metropolice/pain1.wav.vsnd", "mount://gmod/sound/npc/metropolice/pain2.wav.vsnd",
		"mount://gmod/sound/npc/metropolice/pain3.wav.vsnd", "mount://gmod/sound/npc/metropolice/pain4.wav.vsnd"
	];
	private static readonly string[] BodyImpactSoft =
	[
		"mount://gmod/sound/physics/body/body_medium_impact_soft1.wav.vsnd", "mount://gmod/sound/physics/body/body_medium_impact_soft2.wav.vsnd",
		"mount://gmod/sound/physics/body/body_medium_impact_soft3.wav.vsnd", "mount://gmod/sound/physics/body/body_medium_impact_soft4.wav.vsnd",
		"mount://gmod/sound/physics/body/body_medium_impact_soft5.wav.vsnd", "mount://gmod/sound/physics/body/body_medium_impact_soft6.wav.vsnd",
		"mount://gmod/sound/physics/body/body_medium_impact_soft7.wav.vsnd"
	];
	private static readonly string[] BodyImpactHard =
	[
		"mount://gmod/sound/physics/body/body_medium_impact_hard1.wav.vsnd", "mount://gmod/sound/physics/body/body_medium_impact_hard2.wav.vsnd",
		"mount://gmod/sound/physics/body/body_medium_impact_hard3.wav.vsnd", "mount://gmod/sound/physics/body/body_medium_impact_hard4.wav.vsnd",
		"mount://gmod/sound/physics/body/body_medium_impact_hard5.wav.vsnd", "mount://gmod/sound/physics/body/body_medium_impact_hard6.wav.vsnd"
	];
	private static readonly string[] MetalBulletImpacts =
	[
		"mount://gmod/sound/physics/metal/metal_solid_impact_bullet1.wav.vsnd", "mount://gmod/sound/physics/metal/metal_solid_impact_bullet2.wav.vsnd",
		"mount://gmod/sound/physics/metal/metal_solid_impact_bullet3.wav.vsnd", "mount://gmod/sound/physics/metal/metal_solid_impact_bullet4.wav.vsnd"
	];
	private static readonly string[] ShieldHits =
	[
		"mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_01.wav.vsnd", "mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_02.wav.vsnd",
		"mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_03.wav.vsnd", "mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_04.wav.vsnd",
		"mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_05.wav.vsnd", "mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_06.wav.vsnd",
		"mount://gmod/sound/homigrad/physics/shield/bullet_hit_shield_07.wav.vsnd"
	];
	private static readonly string[] BloodbagLoops =
	[
		"mount://gmod/sound/zcity/healing/bloodbag_loop_1.wav.vsnd", "mount://gmod/sound/zcity/healing/bloodbag_loop_2.wav.vsnd",
		"mount://gmod/sound/zcity/healing/bloodbag_loop_3.wav.vsnd", "mount://gmod/sound/zcity/healing/bloodbag_loop_4.wav.vsnd",
		"mount://gmod/sound/zcity/healing/bloodbag_loop_5.wav.vsnd", "mount://gmod/sound/zcity/healing/bloodbag_loop_6.wav.vsnd",
		"mount://gmod/sound/zcity/healing/bloodbag_loop_7.wav.vsnd", "mount://gmod/sound/zcity/healing/bloodbag_loop_8.wav.vsnd"
	];
	private static readonly string[] MedkitTranexamicSfx =
	[
		"mount://gmod/sound/snds_jack_gmod/ez_medical/16.wav.vsnd", "mount://gmod/sound/snds_jack_gmod/ez_medical/17.wav.vsnd",
		"mount://gmod/sound/snds_jack_gmod/ez_medical/18.wav.vsnd"
	];
	private static readonly string[] FoodEatSfx =
	[
		"mount://gmod/sound/snd_jack_hmcd_eat1.wav.vsnd", "mount://gmod/sound/snd_jack_hmcd_eat2.wav.vsnd",
		"mount://gmod/sound/snd_jack_hmcd_eat3.wav.vsnd", "mount://gmod/sound/snd_jack_hmcd_eat4.wav.vsnd"
	];
	private static readonly string[] SeizureMessages =
	[
		"bllllhlhmmmbmmmmbmbmb", "bbb b-bbbbbb bllmbmmbb", "ddgdgg-d bbbglgggg",
		"mmmmammmm aaghbgbblllb", "hhel-bbbphphpppph", "zzzzblzzzmzzzzz"
	];
	private static readonly string[] SeizureBones = [ "pelvis", "spine_1", "head", "arm_lower_L", "arm_lower_R", "leg_lower_L", "leg_lower_R" ];

	private const string SndBurp = "mount://gmod/sound/snd_jack_hmcd_burp.wav.vsnd";
	private const string SndFart = "mount://gmod/sound/snd_jack_hmcd_fart.wav.vsnd";
	private const string SndBloodbagSpear = "mount://gmod/sound/zcity/healing/bloodbag_spear_0.wav.vsnd";
	private const string SndSyringeHiss = "mount://gmod/sound/snd_jack_sss.wav.vsnd";
	private const string SndMedkitPills = "mount://gmod/sound/snds_jack_gmod/ez_medical/15.wav.vsnd";
	private const string SndDislocPop = "mount://gmod/sound/physics/flesh/flesh_impact_hard6.wav.vsnd";

	internal void BroadcastOrgSound( string mountedPath, string fallbackSound, Vector3 pos, float volume = 0.85f, float pitch = 1f, float distance = 1800f )
	{
		if ( !IsFinite( pos ) ) pos = GetVisualCenter();
		PlayOrgSoundRpc( mountedPath ?? "", fallbackSound ?? "", pos, volume, pitch, distance );
	}

	internal void BroadcastRandomOrgSound( string[] mountedPaths, string fallbackSound, Vector3 pos, float volume = 0.85f, float pitchMin = 0.95f, float pitchMax = 1.05f, float distance = 1800f )
	{
		string chosen = (mountedPaths is not null && mountedPaths.Length > 0) ? Game.Random.FromArray( mountedPaths ) : "";
		float pitch = pitchMin < pitchMax ? Game.Random.Float( pitchMin, pitchMax ) : pitchMin;
		BroadcastOrgSound( chosen, fallbackSound, pos, volume, pitch, distance );
	}

	internal void BroadcastRandomBoneCrack( Vector3 pos, float volume = 0.9f )
		=> BroadcastRandomOrgSound( ZGModAssets.BoneCracks, ZSounds.BoneCrack, pos, volume, 0.95f, 1.05f, 1400f );

	internal void BroadcastPainVocal( ZPlayer ply, Vector3 pos, float volume = 0.82f )
	{
		if ( ply is null ) return;
		if ( ply.PlayerClass == ZPlayerClassId.Gordon || ply.PlayerClass == ZPlayerClassId.HeadcrabZombie ) return;
		float pitchShift = ply.PlayerClass == ZPlayerClassId.Furry ? 0.20f : 0f;
		string[] pool = ply.PlayerClass switch
		{
			ZPlayerClassId.Combine => CombinePains,
			ZPlayerClassId.Metrocop => MetrocopPains,
			_ => ply.IsFemaleModel ? FemalePains : ZGModAssets.MalePains
		};
		BroadcastRandomOrgSound( pool, "", pos, volume, 0.94f + pitchShift, 1.06f + pitchShift, 1500f );
	}

	public void SetPulseChecker( ZPlayer checker, float duration = 0.35f )
	{
		if ( !Networking.IsHost ) return;
		if ( !checker.IsValid() || !float.IsFinite( duration ) || duration <= 0f )
		{
			PulseCheckedById = Guid.Empty;
			PulseCheckUntil = 0f;
			return;
		}
		PulseCheckedById = checker.GameObject.Id;
		PulseCheckUntil = Time.Now + duration;
	}
	private Vector3 _lastSkyTracePos;
	private float _nextSkyTraceAt;
	private bool _cachedIndoors;
	private float _nextDryWaterProbeAt;
	private void SyncEffectRemainingTimers()
	{
		if ( !Networking.IsHost ) return;
		float now = Time.Now;
		bool active = Alive && !GodMode;
		float br = active ? MathF.Max( 0f, BurnUntil - now ) : 0f;
		float fr = active ? MathF.Max( 0f, FlashBlindUntil - now ) : 0f;
		float tr = active ? MathF.Max( 0f, TaseredUntil - now ) : 0f;
		float vr = active ? MathF.Max( 0f, VomitingUntil - now ) : 0f;
		float tin = active ? MathF.Max( 0f, TinnitusUntil - now ) : 0f;
		if ( MathF.Abs( BurnRemaining - br ) > 0.05f || (br == 0f && BurnRemaining != 0f) ) BurnRemaining = br;
		if ( MathF.Abs( FlashBlindRemaining - fr ) > 0.05f || (fr == 0f && FlashBlindRemaining != 0f) ) FlashBlindRemaining = fr;
		if ( MathF.Abs( TaserRemaining - tr ) > 0.05f || (tr == 0f && TaserRemaining != 0f) ) TaserRemaining = tr;
		if ( MathF.Abs( VomitRemaining - vr ) > 0.05f || (vr == 0f && VomitRemaining != 0f) ) VomitRemaining = vr;
		if ( MathF.Abs( TinnitusRemaining - tin ) > 0.05f || (tin == 0f && TinnitusRemaining != 0f) ) TinnitusRemaining = tin;
	}

	public void ResetOrganism()
	{
		Alive = true;
		Otrub = false;
		NeedFakeFlag = false;
		CanMove = true;
		CanMoveHead = true;
		Incapacitated = false;
		Critical = false;
		MaxHealth = 100f;
		Health = 100f;

		Blood = 5000f;
		BleedRate = 0f;
		InternalBleed = 0f;
		InternalBleedHeal = 0f;
		BloodType = ZMath.RandomHumanBloodType();
		HemotransfusionShock = 0f;
		Wounds.Clear();
		ArterialWounds.Clear();
		WoundCount = 0;
		ArterialCount = 0;
		ArteriaNeck = RArmArtery = LArmArtery = RLegArtery = LLegArtery = false;
		VomitInThroat = false;
		MaskVomited = false;
		WantToVomit = 0f;
		BleedingMul = 1f;

		LungLDamage = LungRDamage = LungLPuncture = LungRPuncture = 0f;
		Trachea = Pneumothorax = Needle = 0f;
		LungsFunction = true;
		O2Range = 30f;
		O2 = 30f;
		O2Regen = 4f;
		O2CurRegen = 4f;
		CO = CORegen = 0f;
		LastCOBreathe = -100f;
		HoldingBreath = false;
		Choking = false;
		LosingOxy = 0f;
		IsSprayedAt = false;
		Mannitol = Thiamine = 0f;

		Heart = 0f;
		HeartStop = false;
		HeartStopTime = 0f;
		Pulse = 70f;
		Heartbeat = 70f;
		LastHeartbeatTime = Time.Now;

		Brain = 0f;
		Consciousness = 1f;
		Disorientation = 0f;
		Posturing = false;

		Skull = Jaw = Spine1 = Spine2 = Spine3 = Chest = Pelvis = 0f;
		NeckBroken = false;
		BandagedSkull = false;
		Stomach = Intestines = Liver = 0f;
		LLeg = RLeg = LArm = RArm = 0f;
		LLegDislocation = RLegDislocation = LArmDislocation = RArmDislocation = JawDislocation = false;
		LLegAmputated = RLegAmputated = LArmAmputated = RArmAmputated = HeadAmputated = false;

		Shock = Pain = AvgPain = PainAdd = 0f;
		Analgesia = AnalgesiaAdd = Naloxone = NaloxoneAdd = 0f;
		Immobilization = Tranquilizer = 0f;
		ShockTurn = 10f;
		PainLessen = 0f;
		LastHitTime = -100f;
		StunUntil = LightStunUntil = TaseredUntil = FencingUntil = 0f;
		FatalFallDeathAt = -1f;

		Adrenaline = AdrenalineAdd = 0f;
		AdrenalineStorage = 5f;
		NextAdrenalineRegen = 0f;
		StaminaRange = 180f;
		StaminaMax = 180f;
		Stamina = 180f;
		StaminaSub = StaminaSubAdd = 0f;
		StaminaExhaustMul = 1f;
		StaminaRegen = 1f;
		MoveMaxSpeed = 0f;

		Satiety = 0f;
		Hungry = 0f;
		Temperature = 36.7f;
		HeatBuff = 30f;
		NeededTemp = 36.7f;
		_regenHpAccum = 0f;

		Fear = FearAdd = 0f;
		Berserk = 0f;
		BerserkActive = false;
		_berserkStartTime = 0f;
		Noradrenaline = 0f;
		NoradrenalineActive = false;
		Assimilated = 0f;
		FurryInfected = false;
		Handcuffed = false;
		VomitingUntil = 0f;

		Poison1Start = Poison2Start = Poison3Start = Poison4Start = PoisonKcnStart = 0f;
		Poison1Warned = Poison2Warned = Poison3Warned = Poison4Warned = false;
		PoisonKcnPotency = 0f;
		CookCyanideWarned = false;
		_nextKcnMoan = 0f;
		ChemistResistance = 1f;

		RecoilMul = 1f;
		Superfighter = false;
		CantCheckPulse = false;
		NoFreeze = false;
		TinnitusUntil = 0f;
		LocalTinnitusUntil = 0f;
		FlashBlindUntil = 0f;
		BurnUntil = 0f;
		BurnRemaining = 0f;
		FlashBlindRemaining = 0f;
		TaserRemaining = 0f;
		VomitRemaining = 0f;
		TinnitusRemaining = 0f;

		BulletWounds = StabWounds = SlashWounds = Bruises = Burns = ExplosionWounds = 0;
		LastDeathCause = "Unknown";
		LastAttacker = null;
		LastAttackerWeapon = null;
		LastHitForce = Vector3.Zero;
		_dmgStack.Clear();
		_opioidInjectedByUser.Clear();
		_forceAccum = Vector3.Zero;
		_forceAccumTime = 0f;
		DislocationTries = 0;
		NextDislocationTry = 0f;
		_unconEnteredAt = 0f;
		_nextHungerPain = 0f;
		_nextStomachPain = 0f;
		_nextTempPain = 0f;
		_nextHeatVomit = 0f;
		_pendingHeatVomitAt = 0f;
		_nextBloodDrip = 0f;
		_nextDefibRoll = 0f;
		_nextSeizureRoll = 0f;
		_seizureUntil = 0f;
		_nextAgonalBreath = 0f;
		_nextFreezeVocal = 0f;
		_nextColdEvent = 0f;
		_nextRandomEvent = Time.Now + Game.Random.Float( 120f, 320f );
		_nextBurnVocal = 0f;
		_nextBerserkLaugh = 0f;
		_nextBreathCue = 0f;
		_wasHoldingBreath = false;
		_isHeadSubmerged = false;
		_nextPainVocalTime = 0f;
		_spawnedBrainChunks = false;
		_nextHeartbeatSound = 0f;
		_nextTargetPulseSound = 0f;
		_wasLocalOtrub = false;
		PulseCheckedById = Guid.Empty;
		PulseCheckUntil = 0f;
		StopTinnitus( 0.1f );
		StopBurnFx();
		_vomitStreamTicks = 0;
		if ( !IsProxy ) ZGModContent.ResetTinnitusFactor();
		if ( Networking.IsHost && Player is { IsBot: false } ) ResetOwnerTinnitusRpc();
		if ( Player.IsValid() )
		{
			Player.BandagedMask = 0;
			Player.TourniquetMask = 0;
			Player.ApplyAmputationVisuals();
		}
		_nextTick = Time.Now + TickInterval;
		_nextTempTick = Time.Now + 0.5f;
		_nextHpRegen = Time.Now + 30f;
	}

	public void ResetOwnerTinnitus()
	{
		if ( !IsProxy )
		{
			LocalTinnitusUntil = 0f;
			ZGModContent.ResetTinnitusFactor();
			StopTinnitus( 0.1f );
		}
		if ( Networking.IsHost && Player is { IsBot: false } ) ResetOwnerTinnitusRpc();
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Alive ) return;

		// Blood dripping & arterial fountain visuals broadcast to all clients (cl_main.lua:909-958)
		if ( (WoundCount > 0 || ArterialCount > 0) && Time.Now >= _nextBloodDrip && Scene.IsValid() )
		{
			bool art = ArterialCount > 0;
			float interval = art ? 0.04f
				: Math.Clamp( 0.85f / MathF.Max( WoundCount * 0.85f + BleedRate * 2f, 0.75f ), 0.14f, 0.90f );
			_nextBloodDrip = Time.Now + interval;
			var origin = GetVisualCenter();
			if ( art && ArterialWounds.Count > 0 && Player.IsValid() )
			{
				for ( int ai = 0; ai < ArterialWounds.Count; ai++ )
				{
					var aw = ArterialWounds[ai];
					Vector3 aPos = origin;
					Vector3 aDir = aw.SpurtDir.LengthSquared > 0.01f ? aw.SpurtDir : Vector3.Random;
					Vector3 aUp = Vector3.Up;
					if ( Player.TryGetBoneWorld( aw.BoneName ?? "spine_2", out var bt, out _ ) && IsFinite( bt.Position ) )
					{
						aPos = IsFinite( aw.LocalOffset ) ? bt.PointToWorld( aw.LocalOffset ) : bt.Position;
						if ( IsFinite( aw.LocalDir ) && aw.LocalDir.LengthSquared > 0.001f )
							aDir = (bt.Rotation * aw.LocalDir).Normal;
						aUp = bt.Rotation.Up;
					}
					SpawnArterialSquirtRpc( aPos, aDir, aUp, Pulse, ai );
				}
			}
			else
			{
				Vector3 dripPos = origin;
				if ( Wounds.Count > 0 && Player.IsValid() )
				{
					var worst = Wounds[^1];
					if ( Player.TryGetBoneWorld( worst.BoneName ?? "spine_2", out var wbt, out _ ) && IsFinite( wbt.Position ) )
						dripPos = IsFinite( worst.LocalOffset ) ? wbt.PointToWorld( worst.LocalOffset ) : wbt.Position;
				}
				var dripVel = Vector3.Random.WithZ( -0.35f ) * 18f;
				float dripSz = Math.Clamp( 0.95f + BleedRate * 0.04f, 0.95f, 1.7f );
				SpawnBloodDripRpc( dripPos, dripVel, false, dripSz );
			}
		}

		if ( Time.Now < _nextTick )
		{
			if ( BurnUntil > Time.Now || FlashBlindUntil > Time.Now || TaseredUntil > Time.Now || VomitingUntil > Time.Now || TinnitusUntil > Time.Now
				|| BurnRemaining > 0f || FlashBlindRemaining > 0f || TaserRemaining > 0f || VomitRemaining > 0f || TinnitusRemaining > 0f )
				SyncEffectRemainingTimers();
			return;
		}
		float dt = Math.Clamp( Time.Now - _nextTick + TickInterval, 0.05f, 0.35f );
		_nextTick = Time.Now + TickInterval;

		SimulateTick( dt );
	}

	private static float ClampVital( float cur, float fallback, float min, float max )
		=> Math.Clamp( SafeFinite( cur, fallback ), min, max );

	private static float MinVital( float cur, float fallback, float min )
		=> MathF.Max( SafeFinite( cur, fallback ), min );

	private void SanitizeVitals()
	{
		float v;
		if ( (v = ClampVital( Blood, 5000f, 0f, 5200f )) != Blood ) Blood = v;
		if ( (v = MinVital( BleedRate, 0f, 0f )) != BleedRate ) BleedRate = v;
		if ( (v = MinVital( InternalBleed, 0f, 0f )) != InternalBleed ) InternalBleed = v;
		if ( (v = MinVital( InternalBleedHeal, 0f, 0f )) != InternalBleedHeal ) InternalBleedHeal = v;
		if ( (v = MinVital( HemotransfusionShock, 0f, 0f )) != HemotransfusionShock ) HemotransfusionShock = v;
		if ( (v = MinVital( O2Range, 30f, 1f )) != O2Range ) O2Range = v;
		if ( (v = ClampVital( O2, O2Range, 0f, O2Range )) != O2 ) O2 = v;
		if ( (v = MinVital( O2Regen, 4f, 0f )) != O2Regen ) O2Regen = v;
		if ( (v = ClampVital( CO, 0f, 0f, 30f )) != CO ) CO = v;
		if ( (v = ClampVital( Pneumothorax, 0f, 0f, 1f )) != Pneumothorax ) Pneumothorax = v;
		if ( (v = ClampVital( Pulse, 70f, 0f, 200f )) != Pulse ) Pulse = v;
		if ( (v = ClampVital( Heartbeat, 70f, 0f, 400f )) != Heartbeat ) Heartbeat = v;
		if ( (v = ClampVital( Brain, 0f, 0f, BrainMax )) != Brain ) Brain = v;
		if ( (v = ClampVital( Consciousness, 1f, 0f, 1f )) != Consciousness ) Consciousness = v;
		if ( (v = ClampVital( Disorientation, 0f, 0f, 10f )) != Disorientation ) Disorientation = v;
		if ( (v = ClampVital( Shock, 0f, 0f, 70f )) != Shock ) Shock = v;
		if ( (v = ClampVital( Pain, 0f, 0f, 150f )) != Pain ) Pain = v;
		if ( (v = ClampVital( AvgPain, 0f, 0f, 150f )) != AvgPain ) AvgPain = v;
		if ( (v = ClampVital( PainAdd, 0f, 0f, 150f )) != PainAdd ) PainAdd = v;
		if ( (v = ClampVital( Analgesia, 0f, 0f, 4f )) != Analgesia ) Analgesia = v;
		if ( (v = ClampVital( AnalgesiaAdd, 0f, 0f, 4f )) != AnalgesiaAdd ) AnalgesiaAdd = v;
		if ( (v = ClampVital( Naloxone, 0f, 0f, 4f )) != Naloxone ) Naloxone = v;
		if ( (v = ClampVital( NaloxoneAdd, 0f, 0f, 1f )) != NaloxoneAdd ) NaloxoneAdd = v;
		if ( (v = ClampVital( Adrenaline, 0f, 0f, 5f )) != Adrenaline ) Adrenaline = v;
		if ( (v = ClampVital( AdrenalineAdd, 0f, -4f, 4f )) != AdrenalineAdd ) AdrenalineAdd = v;
		if ( (v = MinVital( StaminaRange, 180f, 10f )) != StaminaRange ) StaminaRange = v;
		if ( (v = MinVital( StaminaMax, StaminaRange, 10f )) != StaminaMax ) StaminaMax = v;
		if ( (v = ClampVital( Stamina, StaminaMax, 0f, StaminaMax )) != Stamina ) Stamina = v;
		if ( (v = ClampVital( StaminaRegen, 1f, 0f, 10f )) != StaminaRegen ) StaminaRegen = v;
		if ( (v = ClampVital( Temperature, 36.7f, 15f, 48f )) != Temperature ) Temperature = v;
		if ( (v = MinVital( Berserk, 0f, 0f )) != Berserk ) Berserk = v;
		if ( (v = MinVital( Noradrenaline, 0f, 0f )) != Noradrenaline ) Noradrenaline = v;
	}

	public void SimulateTick( float dt )
	{
		if ( !Alive ) return;
		if ( !float.IsFinite( dt ) || dt <= 0f ) return;
		dt = Math.Clamp( dt, 0.001f, 0.5f );
		SanitizeVitals();

		if ( GodMode )
		{
			ClearHarmfulStatesForGodMode();
			TickGodModeStimulants( dt, Player.IsValid() ? Player : null );
			SyncEffectRemainingTimers();
			return;
		}

		bool needOtrub = false;
		bool needFake = false;
		var ply = Player.IsValid() ? Player : null;

		TickStamina( dt, ply );
		TickLungs( dt, ply, ref needOtrub, ref needFake );
		TickBlood( dt, ply, ref needOtrub );
		TickPain( dt, ply, ref needOtrub, ref needFake );
		TickMetabolism( dt, ply );
		TickPoisons( dt, ply );
		TickPulseAndFear( dt, ply );
		TickTemperature( ply );
		TickStimulantsAndInfection( dt, ply );
		TickFire( dt, ply );
		TickLowKarma( ply, ref needFake );
		TickRandomEvents( ply );

		bool nextCanMove = Spine2 < FakeSpine2 && Spine3 < FakeSpine3 && !Otrub;
		bool nextCanMoveHead = Spine3 < FakeSpine3 && !Otrub;
		if ( CanMove != nextCanMove ) CanMove = nextCanMove;
		if ( CanMoveHead != nextCanMoveHead ) CanMoveHead = nextCanMoveHead;

		if ( !CanMove || !CanMoveHead || IsStunned || Blood < 2700f || O2 < 12f || Consciousness < 0.4f )
			needFake = true;
		if ( (LLegAmputated || RLegAmputated) && Berserk <= 0.3f )
			needFake = true;
		if ( LLeg >= 1f && RLeg >= 1f && Berserk <= 0.3f )
			needFake = true;
		if ( BrainNorm > 0.05f && Game.Random.Float( 0f, 600f ) < BrainNorm * 20f )
			needFake = true;

		if ( BrainNorm < 0.1f && Posturing ) Posturing = false;

		// Natural slow organ recovery if brain is mostly intact
		if ( BrainNorm < 0.4f )
		{
			float rate = Thiamine > 0f ? dt / 480f : dt / 1800f;
			if ( Thiamine > 0f ) Thiamine = ZMath.Approach( Thiamine, 0f, dt / 240f );
			if ( Liver > 0f && Liver < 1f ) Liver = ZMath.Approach( Liver, 0f, rate );
			if ( Heart > 0f && Heart < 1f ) Heart = ZMath.Approach( Heart, 0f, rate );
			if ( Stomach > 0f && Stomach < 1f ) Stomach = ZMath.Approach( Stomach, 0f, rate );
			if ( Intestines > 0f && Intestines < 1f ) Intestines = ZMath.Approach( Intestines, 0f, rate );
			if ( LungLDamage > 0f && LungLDamage < 1f ) LungLDamage = ZMath.Approach( LungLDamage, 0f, rate );
			if ( LungRDamage > 0f && LungRDamage < 1f ) LungRDamage = ZMath.Approach( LungRDamage, 0f, rate );
		}

		// Passive HP regen
		if ( Time.Now >= _nextHpRegen )
		{
			_nextHpRegen = Time.Now + 30f;
			if ( Health < MaxHealth )
				Health = Math.Min( Health + 1.5f, MaxHealth );
		}

		// Otrub state transitions
		bool wasOtrub = Otrub;
		if ( Otrub != needOtrub ) Otrub = needOtrub;
		bool nextNeedFake = needFake || Otrub;
		if ( NeedFakeFlag != nextNeedFake ) NeedFakeFlag = nextNeedFake;

		if ( Otrub && !wasOtrub )
		{
			_unconEnteredAt = Time.Now;
			ply?.OnEnterOtrub();
			// Bystander fear on witnessing unconscious collapse (sv_organism.lua:748-762)
			if ( Scene.IsValid() )
			{
				var myPos = GetVisualCenter();
				var players = ZPlayer.GetAllInScene( Scene );
				for ( int i = 0; i < players.Count; i++ )
				{
					var other = players[i];
					if ( !other.IsValid() || other == ply || !other.Organism.IsValid() || !other.Organism.Alive || other.Organism.Otrub ) continue;
					var oPos = other.Organism.GetVisualCenter();
					if ( oPos.DistanceSquared( myPos ) > 256f * 256f ) continue;
					var los = Scene.Trace.Ray( oPos, myPos ).WithoutTags( "player", "ragdoll", "weapon", "effect", "trigger", "pickup" ).Run();
					if ( !los.Hit )
					{
						other.Organism.AdrenalineAdd = Math.Min( other.Organism.AdrenalineAdd + 0.3f, 4f );
						other.Organism.FearAdd = Math.Min( other.Organism.FearAdd + 0.3f, 3f );
					}
				}
			}
		}
		else if ( !Otrub && wasOtrub )
		{
			if ( Time.Now - _unconEnteredAt > 6f )
			{
				FearAdd = Math.Min( FearAdd + 5f, 3f );
				ply?.Notify( "Ugh... where am I?", ZNotifyTone.Neutral, 4f );
			}
			ply?.OnWakeOtrub();
		}

		if ( FatalFallDeathAt > 0f )
			NeedFakeFlag = true;

		if ( NeedFakeFlag && ply is not null && ply.Fake.IsValid() && !ply.Fake.IsFaked )
		{
			ply.Fake.EnterFake( involuntary: true );
		}

		if ( FatalFallDeathAt > 0f && Alive )
		{
			if ( GodMode || Superfighter )
			{
				FatalFallDeathAt = -1f;
			}
			else if ( Time.Now >= FatalFallDeathAt )
			{
				FatalFallDeathAt = -1f;
				LastDeathCause = "Fatal fall impact";
				KillOrganism();
				return;
			}
		}

		// Death condition: brain >= BrainDeathThreshold (2.8f, 4x original 0.7f)
		// Hold physiology-driven death during an active 10s fatal-fall countdown (external attacks can still finish the victim off).
		bool inFatalFallCountdown = FatalFallDeathAt > 0f && Time.Now < FatalFallDeathAt;
		if ( Brain >= BrainDeathThreshold && Alive && !inFatalFallCountdown )
		{
			if ( Blood < 1800f ) LastDeathCause = "Exsanguination (blood loss)";
			else if ( Poison1Start > 0f || Poison2Start > 0f || Poison3Start > 0f || Poison4Start > 0f || PoisonKcnPotency > 0f )
			{
				if ( LastDeathCause == "Unknown" ) LastDeathCause = "Poisoning / asphyxia";
			}
			else if ( Analgesia > 1.5f && O2 <= 0.5f ) LastDeathCause = "Opioid overdose (respiratory arrest)";
			else if ( LastDeathCause is "Neck tourniquet asphyxiation" or "Starvation" ) { /* preserve exact cause */ }
			else if ( HeartStop ) LastDeathCause = "Cardiac arrest";
			else if ( O2 <= 0.5f ) LastDeathCause = "Asphyxiation";
			else if ( LastDeathCause == "Unknown" ) LastDeathCause = "Severe cerebral trauma";
			KillOrganism();
		}

		SyncEffectRemainingTimers();
	}

	private void ClearHarmfulStatesForGodMode()
	{
		if ( Blood != 5000f ) Blood = 5000f;
		if ( O2 != O2Range ) O2 = O2Range;
		if ( CO != 0f ) CO = 0f;
		CORegen = 0f;
		if ( Pneumothorax != 0f ) Pneumothorax = 0f;
		if ( !LungsFunction ) LungsFunction = true;
		if ( Pain != 0f ) Pain = 0f;
		if ( AvgPain != 0f ) AvgPain = 0f;
		if ( PainAdd != 0f ) PainAdd = 0f;
		if ( Shock != 0f ) Shock = 0f;
		if ( Brain != 0f ) Brain = 0f;
		if ( Consciousness != 1f ) Consciousness = 1f;
		if ( Disorientation != 0f ) Disorientation = 0f;
		if ( Immobilization != 0f ) Immobilization = 0f;
		if ( Tranquilizer != 0f ) Tranquilizer = 0f;
		if ( Posturing ) Posturing = false;
		if ( Stamina != StaminaMax ) Stamina = StaminaMax;
		if ( Pulse != 70f ) Pulse = 70f;
		if ( Heartbeat != 70f ) Heartbeat = 70f;
		if ( HeartStop ) HeartStop = false;
		HeartStopTime = 0f;
		if ( Otrub ) Otrub = false;
		if ( NeedFakeFlag ) NeedFakeFlag = false;
		if ( !CanMove ) CanMove = true;
		if ( !CanMoveHead ) CanMoveHead = true;
		if ( Incapacitated ) Incapacitated = false;
		if ( Critical ) Critical = false;
		if ( Health < MaxHealth ) Health = MaxHealth;
		if ( Temperature != 36.7f ) Temperature = 36.7f;
		HeatBuff = 30f;
		if ( Fear != 0f ) Fear = 0f;
		FearAdd = 0f;
		if ( Hungry != 0f ) Hungry = 0f;
		if ( IsSprayedAt ) IsSprayedAt = false;
		Choking = false;
		if ( VomitInThroat ) VomitInThroat = false;
		if ( MaskVomited ) MaskVomited = false;
		WantToVomit = 0f;
		if ( HemotransfusionShock != 0f ) HemotransfusionShock = 0f;
		if ( Assimilated != 0f ) Assimilated = 0f;
		if ( FurryInfected ) FurryInfected = false;
		if ( BurnUntil != 0f ) BurnUntil = 0f;
		if ( FlashBlindUntil != 0f ) FlashBlindUntil = 0f;
		if ( TaseredUntil != 0f ) TaseredUntil = 0f;
		if ( VomitingUntil != 0f ) VomitingUntil = 0f;
		if ( StunUntil != 0f ) StunUntil = 0f;
		if ( LightStunUntil != 0f ) LightStunUntil = 0f;
		if ( FencingUntil != 0f ) FencingUntil = 0f;
		FatalFallDeathAt = -1f;
		if ( TinnitusUntil != 0f )
		{
			TinnitusUntil = 0f;
			ResetOwnerTinnitus();
		}
		if ( Wounds.Count > 0 ) { Wounds.Clear(); WoundCount = 0; }
		if ( ArterialWounds.Count > 0 ) { ArterialWounds.Clear(); ArterialCount = 0; }
		if ( InternalBleed != 0f ) InternalBleed = 0f;
		if ( BleedRate != 0f ) BleedRate = 0f;
		if ( ArteriaNeck ) ArteriaNeck = false;
		if ( RArmArtery ) RArmArtery = false;
		if ( LArmArtery ) LArmArtery = false;
		if ( RLegArtery ) RLegArtery = false;
		if ( LLegArtery ) LLegArtery = false;
		Poison1Start = Poison2Start = Poison3Start = Poison4Start = PoisonKcnStart = PoisonKcnPotency = 0f;
		Poison1Warned = Poison2Warned = Poison3Warned = Poison4Warned = false;
		if ( Skull != 0f ) Skull = 0f;
		if ( Jaw != 0f ) Jaw = 0f;
		if ( Spine1 != 0f ) Spine1 = 0f;
		if ( Spine2 != 0f ) Spine2 = 0f;
		if ( Spine3 != 0f ) Spine3 = 0f;
		if ( Chest != 0f ) Chest = 0f;
		if ( Pelvis != 0f ) Pelvis = 0f;
		if ( Stomach != 0f ) Stomach = 0f;
		if ( Intestines != 0f ) Intestines = 0f;
		if ( Liver != 0f ) Liver = 0f;
		if ( Heart != 0f ) Heart = 0f;
		if ( LungLDamage != 0f ) LungLDamage = 0f;
		if ( LungRDamage != 0f ) LungRDamage = 0f;
		if ( LungLPuncture != 0f ) LungLPuncture = 0f;
		if ( LungRPuncture != 0f ) LungRPuncture = 0f;
		if ( Trachea != 0f ) Trachea = 0f;
		if ( LLeg != 0f && !LLegAmputated ) LLeg = 0f;
		if ( RLeg != 0f && !RLegAmputated ) RLeg = 0f;
		if ( LArm != 0f && !LArmAmputated ) LArm = 0f;
		if ( RArm != 0f && !RArmAmputated ) RArm = 0f;
		if ( LLegDislocation ) LLegDislocation = false;
		if ( RLegDislocation ) RLegDislocation = false;
		if ( LArmDislocation ) LArmDislocation = false;
		if ( RArmDislocation ) RArmDislocation = false;
		if ( JawDislocation ) JawDislocation = false;
	}

	private void TickGodModeStimulants( float dt, ZPlayer ply )
	{
		// Keep voluntary syringes / stimulants (Adrenaline, Morphine/Analgesia, Naloxone, FURY-13 Berserk, FURY-16 Noradrenaline)
		// progressing & decaying naturally even while GodMode is enabled so screen effects NEVER freeze indefinitely!
		if ( Analgesia > 0f )
			Analgesia = ZMath.Approach( Analgesia, 0f, dt / 240f * (Naloxone * 25f + 1f) );
		if ( AnalgesiaAdd > 0f )
		{
			Analgesia = ZMath.Approach( Analgesia, 4f, dt / 15f );
			AnalgesiaAdd = ZMath.Approach( AnalgesiaAdd, 0f, dt / 15f );
		}
		if ( Naloxone > 0f || NaloxoneAdd > 0f )
			Naloxone = ZMath.Approach( Naloxone, NaloxoneAdd > 0f ? 4f : 0f, NaloxoneAdd > 0f ? dt / 30f : dt / 60f );
		if ( NaloxoneAdd > 0f )
			NaloxoneAdd = ZMath.Approach( NaloxoneAdd, 0f, dt / 15f );

		float adren = Adrenaline;
		if ( AdrenalineAdd > 0f ) adren = ZMath.Approach( adren, 4f, dt / 5f );
		if ( AdrenalineAdd != 0f )
			AdrenalineAdd = ZMath.Approach( AdrenalineAdd, 0f, AdrenalineAdd < 0f ? dt / 30f : dt / 5f );
		if ( adren > 0f ) adren = ZMath.Approach( adren, 0f, dt / 25f );
		if ( Adrenaline != adren ) Adrenaline = adren;

		if ( Berserk > 0f && _berserkStartTime <= 0f ) _berserkStartTime = Time.Now;
		if ( Berserk <= 0f ) { _berserkStartTime = 0f; if ( BerserkActive ) BerserkActive = false; }
		else if ( Time.Now - _berserkStartTime >= 3.95f && !BerserkActive ) BerserkActive = true;
		if ( Berserk > 0f ) Berserk = ZMath.Approach( Berserk, 0f, dt / 60f );

		if ( Noradrenaline > 0f ) Noradrenaline = ZMath.Approach( Noradrenaline, 0f, dt / 45f );
		bool nextNorad = Noradrenaline > 0.0001f;
		if ( NoradrenalineActive != nextNorad ) NoradrenalineActive = nextNorad;
		if ( NoradrenalineActive )
		{
			float r = dt / 60f * Noradrenaline;
			Adrenaline = ZMath.Approach( Adrenaline, 5f, r * 100f );
			Analgesia = ZMath.Approach( Analgesia, 1f, r * 10f );
		}
		if ( BerserkActive && ply is not null && Time.Now >= _nextBerserkLaugh )
		{
			_nextBerserkLaugh = Time.Now + Game.Random.Float( 14f, 28f );
			BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleLaughs : MaleLaughs, "", GetVisualCenter() + Vector3.Up * 18f, 0.85f, 0.94f, 1.06f, 1800f );
		}
	}

	private void TickStamina( float dt, ZPlayer ply )
	{
		float velLen = 0f;
		bool sprinting = false;
		bool crouching = false;
		bool swimming = false;
		if ( ply is not null && ply.Controller.IsValid() && !(ply.Fake?.IsFaked ?? false) )
		{
			swimming = ply.Controller.IsSwimming || (ply.SwimMode is { WaterLevel: >= 0.5f });
			bool groundedOrSwim = ply.Controller.IsOnGround || swimming;
			float rawSpeed = swimming ? ply.Controller.Velocity.Length : ply.Controller.Velocity.WithZ( 0 ).Length;
			bool isRivulet = ply.PlayerClass == ZPlayerClassId.Slugcat && ply.SlugcatVariant == 3;
			float runSpeed = isRivulet
				? 1000f
				: (BerserkActive ? MathF.Min( 500f, 400f + 25f * Berserk ) : MathF.Max( ZConVars.MoveRunSpeed, 1f ));
			float maxSpd = MoveMaxSpeed > 1f ? MoveMaxSpeed : MathF.Max( ply.Controller.RunSpeed, runSpeed );
			float clampedSpeed = float.IsFinite( rawSpeed ) ? Math.Clamp( rawSpeed, 0f, MathF.Max( maxSpd, 1f ) ) : 0f;
			float sprintMul = Math.Clamp( SafeFinite( StaminaSprintMul, 1f ), 0.01f, 10f );
			float denom = MathF.Max( runSpeed / sprintMul, 1f );
			velLen = clampedSpeed / denom;
			bool anyMoveInput = ply.IsBot ? (rawSpeed > 10f) : (ply.NetInputMove.LengthSquared > 0.01f);
			// sv_stamina.lua:56-57: gate on grounded or swimming, WASD held, sprinting, stamina > 20
			sprinting = groundedOrSwim && anyMoveInput && ply.IsSprintingInput && velLen > 0.05f && Stamina > 20f;
			crouching = ply.IsCrouching;
		}

		float sprintSub = sprinting ? (swimming ? 2f : 1f) * MathF.Sqrt( Math.Clamp( velLen, 0f, 10f ) ) : 0f;
		float subAdd = Superfighter ? StaminaSubAdd * 0.25f : StaminaSubAdd;
		StaminaSubAdd = 0f;

		// Rib fracture aggravation when exerting (sv_stamina.lua:65-68: 10Hz * sprintSub / 200 * chest)
		if ( Chest > 0.3f && sprintSub > 0.1f )
		{
			LungLPuncture = Math.Min( LungLPuncture + sprintSub / 20f * Chest * dt, 1f );
			LungRPuncture = Math.Min( LungRPuncture + sprintSub / 20f * Chest * dt, 1f );
		}

		float sub = (sprintSub + subAdd + (Analgesia > 1.7f && Stamina > 10f ? 2f : 0f)) * StaminaExhaustMul / MathF.Max( 1f + Berserk, 0.1f );
		if ( O2 < 10f ) sub = 0f;

		float rawWeight = ply?.GetTotalWeight() ?? 0f;
		float totalWeight = float.IsFinite( rawWeight ) ? MathF.Max( 0f, rawWeight ) : 0f;
		float weightPen = Math.Clamp( 1f / ZMath.CalculateWeight( totalWeight, 250f ) - 1f, 0f, 1f );
		// sv_stamina.lua:80: only face == "mask2" doubles weight stamina penalty (not gasmask1)
		bool muffledMask = string.Equals( ply?.Armor?.FaceId, "mask2", StringComparison.OrdinalIgnoreCase );
		sub += sub * weightPen * (muffledMask ? 2f : 1f);
		StaminaSub = sub;

		float o2Frac = O2 / MathF.Max( O2Range, 1f );
		float stam = Math.Max( Stamina - sub * dt * 16f * (2f - o2Frac), 0f );

		float nextStamMax = MathF.Max( 10f, (Superfighter ? 2f : 1f)
			* ((StaminaRange * (1f - Pneumothorax * 0.5f) + Adrenaline * 20f) * Math.Max( 1f - HemotransfusionShock, 0.2f ))
			* Math.Max( 1f - Hungry / 100f, 0.65f ) );
		if ( StaminaMax != nextStamMax )
			StaminaMax = nextStamMax;
		else
			nextStamMax = StaminaMax;

		if ( !HoldingBreath && LungsFunction )
		{
			// sh_gordon.lua:30,39: StaminaRegen multiplier (Gordon HEV defaults to 75% power -> 1 + 3 * 0.75 = 3.25)
			float regenMul = StaminaRegen;
			if ( ply?.PlayerClass == ZPlayerClassId.Gordon && MathF.Abs( regenMul - 1f ) < 0.001f )
				regenMul = 3.25f;
			float regen = regenMul * dt * 12f
				* MathF.Sqrt( Math.Max( stam / Math.Max( nextStamMax, 1f ), 0.2f ) )
				* (Noradrenaline * 0.5f + 1f)
				* o2Frac
				* (Adrenaline / 16f + 1f)
				* (Satiety / 700f + 1f)
				* (crouching && velLen < 0.1f ? 1.1f : 1f);
			stam = Math.Min( stam + regen, nextStamMax );
		}

		if ( Time.Now >= NextAdrenalineRegen )
		{
			AdrenalineStorage = ZMath.Approach( AdrenalineStorage, 5f, dt / 60f * (Satiety * 0.01f + 1f) );
		}

		if ( ZConVars.InfStamina )
		{
			StaminaSub = 0f;
			stam = nextStamMax;
		}
		if ( Stamina != stam )
			Stamina = stam;
	}

	private void TickLungs( float dt, ZPlayer ply, ref bool needOtrub, ref bool needFake )
	{
		float o2Range = MathF.Max( O2Range, 1f );
		float o2 = O2;
		LosingOxy = dt * Math.Clamp( o2 / o2Range, 0.25f, 1f );
		o2 = Math.Max( o2 - LosingOxy, 0f );

		if ( HoldingBreath && (Stamina < 90f || o2 <= 10f || O2Regen <= 0f || O2CurRegen <= 0f) )
			HoldingBreath = false;

		// Hold-breath inhale / exhale broadcast audio (sv_lungs.lua:57-91)
		if ( HoldingBreath != _wasHoldingBreath )
		{
			_wasHoldingBreath = HoldingBreath;
			if ( ply is not null && ply.PlayerClass != ZPlayerClassId.Gordon && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie )
			{
				var headSoundPos = ply.Fake?.IsFaked == true ? ply.Fake.GetHeadTransform().Position : ply.GetEyeTransform().Position;
				var pool = HoldingBreath
					? (ply.IsFemaleModel ? InhaleFemale : InhaleMale)
					: (ply.IsFemaleModel ? ExhaleFemale : ExhaleMale);
				BroadcastRandomOrgSound( pool, HoldingBreath ? ZSounds.Gasp : "", headSoundPos, 0.65f, 0.96f, 1.04f, 900f );
			}
		}

		// Head-submerged underwater check (sv_lungs.lua:35, 200-203) — skip dry land sphere trace when MoveModeSwim reports dry
		bool inWater = false;
		if ( ply is not null )
		{
			bool faked = ply.Fake?.IsFaked ?? false;
			if ( !faked && ply.SwimMode.IsValid() )
			{
				if ( ply.SwimMode.WaterLevel >= 0.85f )
					inWater = true;
				else if ( (ply.SwimMode.WaterLevel > 0.05f || ply.Controller?.IsSwimming == true) && Scene.IsValid() )
				{
					var headPos = ply.GetEyeTransform().Position;
					inWater = Scene.Trace.Sphere( 2f, headPos, headPos ).WithTag( "water" ).HitTriggersOnly().Run().Hit;
				}
			}
			else if ( Scene.IsValid() && (faked || _isHeadSubmerged || Time.Now >= _nextDryWaterProbeAt) )
			{
				if ( !faked ) _nextDryWaterProbeAt = Time.Now + 0.5f;
				var headPos = faked ? ply.Fake.GetHeadTransform().Position : ply.GetEyeTransform().Position;
				inWater = Scene.Trace.Sphere( 2f, headPos, headPos ).WithTag( "water" ).HitTriggersOnly().Run().Hit;
			}
		}
		_isHeadSubmerged = inWater;

		bool canBreathe = BerserkActive || (!HeartStop && Alive && !(BrainNorm >= 0.4f && Game.Random.Float( 0f, Math.Max( 1f, 10f - BrainNorm * 10f ) ) < 4f) && LungsFunction);
		if ( canBreathe && inWater ) canBreathe = false;
		if ( Choking ) { needFake = true; canBreathe = false; }
		if ( VomitInThroat ) canBreathe = false;
		Choking = false;

		// Check if faked player rolled off their back to clear vomit in throat (sv_blood.lua:66-86; no unconscious auto-clear)
		if ( VomitInThroat && ply is not null )
		{
			var faceFwd = GetFaceForwardVector( ply );
			if ( faceFwd.z < 0.25f )
			{
				VomitInThroat = false;
				var vPos = ply.Fake?.IsFaked == true ? ply.Fake.GetHeadTransform().Position : ply.GetEyeTransform().Position;
				ply.Notify( "Coughed the blood out of my throat...", ZNotifyTone.Neutral, 3f );
				BroadcastOrgSound( ZGModAssets.SndVomit, "", vPos, 0.72f, Game.Random.Float( 0.94f, 1.06f ), 1200f );
				BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleBloodCoughs : MaleBloodCoughs, "", vPos, 0.75f, 0.95f, 1.05f, 1400f );
				StartBloodVomitStreamRpc( true );
			}
		}

		if ( Needle > 0f ) Needle = ZMath.Approach( Needle, 0f, dt / 1200f );
		bool pneumoActive = (LungLPuncture >= 0.99f || LungRPuncture >= 0.99f) && Needle <= 0f;
		float pneumoCap = (LungLPuncture + LungRPuncture) * 0.5f;
		float nextPneumo = pneumoActive
			? Math.Min( Pneumothorax + dt / 180f * (LungLPuncture + LungRPuncture), pneumoCap )
			: Math.Max( Pneumothorax - dt / 10f, 0f );
		if ( nextPneumo != Pneumothorax ) Pneumothorax = nextPneumo;

		CORegen = (Time.Now - LastCOBreathe < 1f) ? ZMath.Approach( CORegen, 30f, dt ) : ZMath.Approach( CORegen, 0f, dt * 0.5f );
		float co = CO > 0f ? Math.Max( CO - dt, 0f ) : 0f;

		float nextO2CurRegen;
		if ( canBreathe )
		{
			float oxygenate = Math.Max( ((1f - LungLDamage) + (1f - LungRDamage)) * 0.5f, 0.5f ) * (1f - Trachea) * (O2Regen / 4f) * (inWater ? 0f : 0.5f);
			float lerp = Math.Clamp( (Pulse - 20f) / 20f, 0f, 1f );
			float regen = lerp * O2Regen * oxygenate * Game.Random.Float( 0.95f, 1.05f );
			if ( CORegen > 0f ) co = Math.Min( co + dt * 1.5f, 30f );
			float coCons = Math.Clamp( (30f - co) / 30f, 0f, 1f );
			if ( coCons < Consciousness ) Consciousness = coCons;

			float tempMul = Temperature > 38f ? ZMath.Remap( Temperature, 38f, 41f, 1f, 0.1f ) : 1f;
			// Opioid overdose respiratory depression (Analgesia > 1.7 suppresses breathing drive -> fatal without Naloxone)
			float opioidDepress = Analgesia > 1.7f ? Math.Clamp( 1f - (Analgesia - 1.7f) * 1.5f, 0f, 1f ) : 1f;
			float regenerate = regen * dt * 4f * (Stamina / Math.Max( StaminaMax, 1f )) * (MaskVomited ? 0f : 1f) * tempMul * opioidDepress;
			float o2Cap = o2Range * Math.Max( 1f - Pneumothorax * Pneumothorax, 0.1f ) * Math.Min( Blood / 4500f, 1f ) * Math.Max( 1f - (LungLDamage + LungRDamage) * 0.5f, 0.5f );
			float add = regenerate * Math.Clamp( o2 / o2Range, 0.25f, 1f ) * (HoldingBreath ? 0f : 1f) * (IsSprayedAt ? 0f : 1f) * Math.Min( 10f / Math.Max( co, 1f ), 1f );
			o2 = Math.Min( o2 + add, o2Cap );
			nextO2CurRegen = regenerate;
			if ( co > 0f ) o2 = Math.Max( o2 - nextO2CurRegen * 1.1f * (co / 30f), 0f );
		}
		else
		{
			nextO2CurRegen = 0f;
		}
		if ( co != CO ) CO = co;
		// O2CurRegen is recomputed fresh each tick with ±5% breath jitter (not iteratively accumulated), so damp healthy noise while syncing 0-crossings immediately
		if ( (nextO2CurRegen <= 0f) != (O2CurRegen <= 0f) || MathF.Abs( O2CurRegen - nextO2CurRegen ) >= 0.1f )
			O2CurRegen = nextO2CurRegen;
		if ( IsSprayedAt ) IsSprayedAt = false;

		// Hypoxia wheeze & underwater drowning audio cues (cl_main.lua:817-838)
		if ( Alive && Analgesia <= 1.5f && Heartbeat > 1f && Time.Now >= _nextBreathCue && ply is not null )
		{
			float cuePeriod = 90f / Math.Clamp( Heartbeat + (o2 - 30f), 1f, 120f ) + (o2 < 20f ? 5f : 0f);
			if ( !inWater && o2 < 20f && nextO2CurRegen <= dt * 0.5f )
			{
				_nextBreathCue = Time.Now + cuePeriod;
				var pos = ply.Fake?.IsFaked == true ? ply.Fake.GetHeadTransform().Position : ply.GetEyeTransform().Position;
				BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleWheezes : MaleWheezes, ZSounds.Gasp, pos, 0.52f, 0.96f, 1.04f, 900f );
			}
			else if ( inWater && o2 < 15f )
			{
				_nextBreathCue = Time.Now + cuePeriod;
				var pos = ply.Fake?.IsFaked == true ? ply.Fake.GetHeadTransform().Position : ply.GetEyeTransform().Position;
				BroadcastRandomOrgSound( DrownSounds, ZSounds.Gasp, pos, 0.72f, 0.96f, 1.04f, 1100f );
			}
		}

		if ( BerserkActive )
		{
			if ( o2 < 5f ) o2 = 5f;
			if ( Brain > 0.5f * BrainDeathScale ) Brain = 0.5f * BrainDeathScale;
		}
		if ( O2 != o2 )
			O2 = o2;

		// Inner-monologue hypoxia prompts
		if ( !Otrub && nextO2CurRegen < LosingOxy && Analgesia <= 1.5f && !HeartStop && ply is not null )
		{
			if ( MaskVomited )
				ply.Notify( O2 < 15f ? "DROP THE MASK!" : "I can't breathe in this mask... I need to take it off.", ZNotifyTone.Danger, 5f, "maskvomit", 15f );
			else if ( O2 < 6f )
				ply.Notify( "Oxygen... please...", ZNotifyTone.Danger, 4f, "lowoxy2", 20f );
			else if ( O2 < 12f )
				ply.Notify( "I'm gasping for air... going to faint...", ZNotifyTone.Warn, 4f, "lowoxy", 20f );
			else if ( O2 < 22f )
				ply.Notify( "I'm struggling to breathe...", ZNotifyTone.Neutral, 4f, "lowintake", 35f );
		}

		if ( Pneumothorax > 0.5f ) ply?.Notify( "I'm really struggling to breathe...", ZNotifyTone.Danger, 5f, "pneumo3", 30f );
		else if ( Pneumothorax > 0.25f ) ply?.Notify( "It's getting harder to breathe.", ZNotifyTone.Warn, 5f, "pneumo2", 40f );
		else if ( Pneumothorax > 0.05f ) ply?.Notify( "I can feel something filling my lungs.", ZNotifyTone.Neutral, 5f, "pneumo1", 50f );

		if ( Analgesia > 1.7f && !BerserkActive && Game.Random.Float( 0f, 500f ) < Analgesia )
			LungsFunction = false;

		if ( o2 <= 0.01f ) { if ( Game.Random.Int( 1, 50 ) == 1 && LungsFunction ) LungsFunction = false; }
		else if ( Analgesia <= 1.7f && !LungsFunction && Game.Random.Int( 1, 50 ) == 1 ) LungsFunction = true;
		if ( ((LungLDamage >= 1f && LungRDamage >= 1f) || HeartStop) && LungsFunction ) LungsFunction = false;

		if ( o2 < 10f ) StunPlayer( 3f );
		if ( o2 < 12f ) { needFake = true; LightStunPlayer( 3f ); }
		if ( o2 < 4f ) needOtrub = true;

		float k = ZMath.HalfValue2( o2, o2Range, 0.5f );
		if ( Skull >= 0.6f || BrainNorm >= 0.6f ) k = 0f;

		if ( Skull < 1f && Skull >= 0.5f && BandagedSkull )
			Skull = ZMath.Approach( Skull, 0f, dt / 600f );

		if ( BrainNorm >= 0.3f )
		{
			if ( BrainNorm >= 0.5f && !HeartStop && Game.Random.Int( 1, 60 ) == 1 ) HeartStop = true;
			if ( BrainNorm > 0.35f && !HeartStop && !LungsFunction && Game.Random.Int( 1, 60 ) == 1 ) LungsFunction = true;
			needOtrub = true;
		}
		float brain = Brain;
		if ( Skull >= 1f ) brain = Math.Min( brain + dt / 1000f, BrainMax );

		// Severe penetrating/hemorrhagic brain trauma (>= 50% of BrainMax) rapidly worsens via cerebral edema unless Mannitol is active;
		// mild bump concussions stabilize and slowly recover instead of spiraling into death.
		if ( brain >= 0.50f * BrainMax && Mannitol <= 0f )
			brain = Math.Min( brain + dt * 0.035f, BrainMax );

		float brainHealMul = (Mannitol > 0f && brain < 0.6f * BrainMax)
			? 1f
			: ((brain > 0.02f && brain < 0.45f * BrainMax && k >= 0.25f && o2 >= 4f) ? 0.18f : 0f);
		if ( brainHealMul > 0f ) brain = Math.Max( brain - dt / 400f * brainHealMul, 0f );
		if ( Mannitol > 0f ) Mannitol = ZMath.Approach( Mannitol, 0f, dt / 200f );

		if ( k < 0.25f )
		{
			float denom = brain < 0.3f * BrainMax ? 300f : 120f;
			brain = Math.Min( brain + dt / denom * BrainDeathScale * Math.Min( (o2 < 0.25f ? 1f : 0f) + Skull, 1f ), BrainMax );
		}
		if ( brain != Brain ) Brain = brain;
	}

	private void TickBlood( float dt, ZPlayer ply, ref bool needOtrub )
	{
		float adren = Math.Clamp( Adrenaline, 0f, 2f );

		if ( Blood < 5000f && InternalBleed < 0.5f && BleedRate < 0.05f && Wounds.Count == 0 && ArterialWounds.Count == 0 && Pulse > 5f )
		{
			Blood = Math.Min( Blood + dt * 5f * (adren * 1.5f + 1f) * (Satiety / 100f + 1f) * Pulse / 70f, 5000f );
		}

		if ( HemotransfusionShock > 0f )
		{
			HemotransfusionShock = Math.Max( HemotransfusionShock - dt / 200f, 0f );
			InternalBleed += dt / 30f;
		}

		if ( ArteriaNeck && O2 > 0f ) O2 = Math.Max( O2 - dt * 5f, 0f );

		float tempFactor = Math.Clamp( (Temperature < 30f ? Temperature - 30f : 0f) * 0.25f + 1f, 0.25f, 1f );
		float bloodConsCap = Math.Clamp( Blood / 3000f, 0f, 1f ) * tempFactor;
		if ( bloodConsCap < Consciousness ) Consciousness = bloodConsCap;

		float beatsPerSec = BleedRate <= 0.001f ? 7f : Math.Clamp( 60f / Math.Max( Pulse, 2f ) / (BleedRate / 15f), 0.3f, 7f );
		float bleedOutSpeed = 0f;
		float extBleedPerSec = 0f;
		float coagRate = 0f;
		float totalWoundSize = 0f;
		for ( int i = Wounds.Count - 1; i >= 0; i-- )
		{
			var w = Wounds[i];
			if ( !float.IsFinite( w.Size ) || w.Size <= 0.001f ) { Wounds.RemoveAt( i ); continue; }
			float r1 = Game.Random.Float( 4f, 10f );
			float r2 = Game.Random.Float( 0.5f, 1f );
			float loss = r1 * w.Size * dt * Math.Max( Pulse, 20f ) / 70f * 2.0f * (1f - Math.Min( adren / 6f, 0.5f )) * BleedingMul * 0.02f;
			float coag = 2f * dt * r2 * (adren * 0.1f + 1f) * 0.04f;
			Blood = Math.Max( Blood - loss, 1f );
			w.Size = Math.Max( w.Size - coag, 0f );
			bleedOutSpeed += (loss / r1) * 3f; // sv_blood.lua:118
			extBleedPerSec += loss / Math.Max( dt, 0.01f );
			coagRate += coag / Math.Max( dt, 0.01f );
			if ( w.Size <= 0.001f ) Wounds.RemoveAt( i );
			else totalWoundSize += w.Size;
		}

		if ( Heart >= 0.99f )
		{
			float hLoss = dt * 100f * Pulse / 70f;
			Blood = Math.Max( Blood - hLoss, 0f );
			bleedOutSpeed += hLoss; // sv_blood.lua:138
			extBleedPerSec += hLoss / Math.Max( dt, 0.01f );
		}
		bleedOutSpeed /= (beatsPerSec + 2f); // sv_blood.lua:146

		float bleedOutSpeed2 = 0f;
		float nextArteryPump = 1f / Math.Max( Pulse, 10f );
		float pumpPeriod = Math.Max( nextArteryPump * 2f, dt );
		for ( int i = ArterialWounds.Count - 1; i >= 0; i-- )
		{
			var w = ArterialWounds[i];
			if ( !float.IsFinite( w.Size ) || w.Size <= 0.001f )
			{
				ClearArteryFlag( w.ArteryKey );
				ArterialWounds.RemoveAt( i );
				continue;
			}
			// Exact sv_blood.lua:152 arterial bleed indicator + continuous average ml/s for incapacitation
			bleedOutSpeed2 += w.Size * dt * 0.2f * Math.Max( Pulse, 20f ) / 80f;
			extBleedPerSec += w.Size * 4.5f * (Math.Max( Pulse, 20f ) / 80f) * Math.Min( 1f, dt / pumpPeriod );
			if ( Time.Now >= w.LastBleed + nextArteryPump * 2f )
			{
				w.LastBleed = Time.Now;
				float aLoss = w.Size * dt * 4.5f * Math.Max( Pulse, 20f ) / 80f;
				Blood = Math.Max( Blood - aLoss, 1f );
			}
		}
		bleedOutSpeed2 /= nextArteryPump; // sv_blood.lua:174 (Pulse=70 -> neck 17.15, leg 11.03, arm 7.35)

		WoundCount = Wounds.Count;
		ArterialCount = ArterialWounds.Count;

		float bloodThresh = (2400f / (adren / 3f + 1f)) * ((MathF.Cos( Time.Now * 0.5f ) + 1f) * 0.05f + 1f);
		if ( Blood < bloodThresh ) needOtrub = true;
		if ( !Otrub && Blood < 2900f )
			ply?.Notify( "I can't feel anything... think I'm going to faint...", ZNotifyTone.Danger, 5f, "blood2", 40f );

		float iBleed = InternalBleed / 14f;
		InternalBleed = ZMath.Approach( InternalBleed, 0f, InternalBleedHeal > 0f ? dt * 0.5f : dt / 55f );
		InternalBleedHeal = ZMath.Approach( InternalBleedHeal, 0f, dt * 0.5f );
		float intBleedPerSec = 0f;
		if ( iBleed > 0f )
		{
			float iLoss = iBleed * dt * 10f * Pulse / 70f;
			Blood = Math.Max( Blood - iLoss, 1f );
			intBleedPerSec = iLoss / Math.Max( dt, 0.01f );
		}

		if ( (InternalBleed > 1f || Pneumothorax > 0f) && Blood > 2000f && O2 > 0f )
		{
			WantToVomit += Game.Random.Float( 0f, InternalBleed / 1000f + Pneumothorax / 200f ) * dt * 5f;
			if ( WantToVomit > 1f )
			{
				WantToVomit = 0f;
				TriggerVomit( ply, true );
			}
		}

		// Exact sv_blood.lua:223 external BleedRate (excludes internal bleed)
		BleedRate = bleedOutSpeed + bleedOutSpeed2;

		// Incapacitation check including fatal bleed trajectory (sv_blood.lua:205-215)
		float totalBleedPerSec = extBleedPerSec + intBleedPerSec;
		bool bleedingWontStop = false;
		if ( totalBleedPerSec > 0.1f )
		{
			if ( ArterialCount > 0 || Blood <= 2500f )
			{
				bleedingWontStop = true;
			}
			else
			{
				float timeToUncon = (Blood - 2500f) / totalBleedPerSec;
				bool willClot = (coagRate * timeToUncon) > (totalWoundSize * 0.5f) && InternalBleed < 1f;
				bool canWakePain = PainLessen > 0.001f && ((Pain - 5f) / (PainLessen / Math.Max( dt, 0.01f ))) < timeToUncon && Blood > 3000f;
				bleedingWontStop = !willClot && !canWakePain;
			}
		}

		Incapacitated = Otrub && (bleedingWontStop || Blood < 2500f || BrainNorm > 0.4f || Pulse < 15f || O2 < 5f || Trachea >= 0.5f || HeartStop || Spine3 >= FakeSpine3 || Spine2 >= FakeSpine2);
		Critical = BrainNorm > 0.4f || Heart > 0.6f || Trachea >= 0.6f;
	}

	public void TriggerVomit( ZPlayer ply, bool bloody = false )
	{
		Blood = Math.Max( Blood - (bloody ? 200f : 40f), 0f );
		VomitingUntil = Time.Now + 1.5f;
		var faceFwd = GetFaceForwardVector( ply );
		bool onSpine = faceFwd.z > 0.25f;
		if ( onSpine ) VomitInThroat = true;

		var vPos = ply.IsValid() && ply.Fake.IsValid() && ply.Fake.IsFaked
			? ply.Fake.GetHeadTransform().Position
			: GetVisualCenter() + Vector3.Up * 18f;
		bool isFem = ply.IsValid() && ply.IsFemaleModel;
		BroadcastRandomOrgSound( isFem ? FemaleBloodCoughs : MaleBloodCoughs, "", vPos, 0.78f, 0.94f, 1.06f, 1400f );
		if ( !onSpine )
			BroadcastOrgSound( ZGModAssets.SndVomit, "", vPos, 0.72f, Game.Random.Float( 0.92f, 1.08f ), 1200f );

		// Exact sv_blood.lua:251: any voice-changing face mask (gasmask1, mask1, mask2) catches vomit & syncs to Armor.FaceVomited
		bool hasMouthMask = ply.IsValid() && ply.Armor.IsValid() && (ply.Armor.HasGasMask
			|| string.Equals( ply.Armor.FaceId, "gasmask1", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( ply.Armor.FaceId, "mask1", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( ply.Armor.FaceId, "mask2", StringComparison.OrdinalIgnoreCase ));
		if ( hasMouthMask )
		{
			MaskVomited = true;
			ply.Armor.FaceVomited = true;
		}
		else if ( !onSpine )
		{
			StartBloodVomitStreamRpc( bloody );
		}

		if ( bloody && ply.IsValid() )
			ply.Notify( "That's... that's blood I just vomited...", ZNotifyTone.Danger, 5f, "vomit", 15f );
	}

	public bool CheckPainShock()
	{
		float analgMul = Analgesia * 4f + 1f;
		return Shock > ShockTurn * 4f * analgMul;
	}

	private void TickPain( float dt, ZPlayer ply, ref bool needOtrub, ref bool needFake )
	{
		float adrenMul = Math.Clamp( 1f + Adrenaline, 1f, 1.2f );
		float analgMul = Analgesia * 4f + 1f;
		ShockTurn = 10f * (!Otrub ? 1f : 0.1f);

		float shock = Shock;
		if ( shock > 0f && Time.Now - LastHitTime > 1.5f )
			shock = Math.Max( shock - dt * 4f * (Otrub ? 1f : 0.5f), 0f );
		if ( Immobilization > 0f )
			Immobilization = Math.Max( Immobilization - dt * 2f * adrenMul, 0f );

		float add = Math.Min( dt * 20f, PainAdd );
		float sub = add <= 0.2f ? (dt * 2f * (Otrub ? 2f : 1f) + dt * Analgesia * 4f) : 0f;

		if ( Adrenaline > 0.5f )
		{
			float f = Math.Max( 1f - Adrenaline, 0.05f ) / 1.5f;
			add *= f;
			sub *= f;
		}
		float disorient = Disorientation;
		if ( Pain > 60f && !Otrub )
		{
			add /= 5f;
			sub /= (Pain > 70f && add > 0.01f) ? 20f : 5f;
			disorient = Math.Max( Pain / 50f, disorient );
			FearAdd = Math.Max( FearAdd, 1f );
		}

		disorient = Math.Min( disorient, 10f );
		if ( Pain > 80f ) shock = ZMath.Approach( shock, 70f, dt * 4f );
		if ( Shock != shock ) Shock = shock;

		float cons = Consciousness;
		if ( shock > 30f * analgMul || Otrub )
			cons = ZMath.Approach( cons, 0.1f, dt / 5f );

		if ( Tranquilizer > 0f )
		{
			Tranquilizer = ZMath.Approach( Tranquilizer, 0f, Tranquilizer > 1f ? dt / 5f : dt / 30f );
			cons = ZMath.Approach( cons, 0f, dt / 30f * Tranquilizer );
		}
		else
		{
			float targetCons = Blood < 3000f ? Math.Clamp( (Blood - 2500f) / 500f, 0f, 1f ) : 1f;
			cons = ZMath.Approach( cons, targetCons, dt / 15f );
		}
		cons = Math.Clamp( cons, 0f, 1f );
		if ( Consciousness != cons )
			Consciousness = cons;

		if ( cons < 0.1f ) needOtrub = true;
		if ( cons < 0.4f ) needFake = true;

		float avgPain = Math.Min( AvgPain + add, 150f );
		if ( avgPain > 0f && Time.Now - LastHitTime > 1f ) avgPain = Math.Max( avgPain - sub, 0f );
		if ( AvgPain != avgPain ) AvgPain = avgPain;
		PainLessen = sub;
		float nextPain = avgPain * Math.Max( 1f - Adrenaline / 4f, 0.75f ) * Math.Max( 1f - Analgesia, 0f );
		if ( Pain != nextPain ) Pain = nextPain;
		if ( PainAdd > 0f )
		{
			float nextPainAdd = Math.Clamp( PainAdd - add * analgMul, 0f, 150f );
			if ( PainAdd != nextPainAdd ) PainAdd = nextPainAdd;
		}

		if ( CheckPainShock() ) needOtrub = true;

		if ( Analgesia > 0f )
			Analgesia = ZMath.Approach( Analgesia, 0f, dt / 240f * (Naloxone * 25f + 1f) );
		if ( AnalgesiaAdd > 0f )
		{
			Analgesia = ZMath.Approach( Analgesia, 4f, dt / 15f );
			AnalgesiaAdd = ZMath.Approach( AnalgesiaAdd, 0f, dt / 15f );
		}
		if ( Analgesia > 1.5f )
			ply?.Notify( "Ohhh... everything feels so floaty and good...", ZNotifyTone.Info, 4f, "drugged", 28f );

		if ( Naloxone > 0f || NaloxoneAdd > 0f )
			Naloxone = ZMath.Approach( Naloxone, NaloxoneAdd > 0f ? 4f : 0f, NaloxoneAdd > 0f ? dt / 30f : dt / 60f );
		if ( NaloxoneAdd > 0f )
			NaloxoneAdd = ZMath.Approach( NaloxoneAdd, 0f, dt / 15f );

		float adren = Adrenaline;
		if ( AdrenalineAdd > 0f ) adren = ZMath.Approach( adren, 4f, dt / 5f );
		if ( AdrenalineAdd != 0f )
			AdrenalineAdd = ZMath.Approach( AdrenalineAdd, 0f, AdrenalineAdd < 0f ? dt / 30f : dt / 5f );
		if ( adren > 0f ) adren = ZMath.Approach( adren, 0f, dt / 25f );
		if ( Adrenaline != adren ) Adrenaline = adren;

		// Partial limb injuries heal; full fractures (== 1) wait for splinting
		if ( LLeg > 0f && LLeg < 1f && !LLegAmputated ) LLeg = Math.Max( LLeg - dt / 240f, 0f );
		if ( RLeg > 0f && RLeg < 1f && !RLegAmputated ) RLeg = Math.Max( RLeg - dt / 240f, 0f );
		if ( LArm > 0f && LArm < 1f && !LArmAmputated ) LArm = Math.Max( LArm - dt / 240f, 0f );
		if ( RArm > 0f && RArm < 1f && !RArmAmputated ) RArm = Math.Max( RArm - dt / 240f, 0f );

		if ( disorient > 0f ) disorient = ZMath.Approach( disorient, 0f, dt / 5f );
		if ( Disorientation != disorient ) Disorientation = disorient;
	}

	private void TickMetabolism( float dt, ZPlayer ply )
	{
		if ( Satiety <= 0f && ZConVars.HungerSystem )
		{
			if ( Hungry < 100f ) Hungry = Math.Clamp( Hungry + dt * 0.01f, 0f, 100f );
			if ( Hungry > 45f && Time.Now >= _nextHungerPain )
			{
				_nextHungerPain = Time.Now + MathF.Max( Game.Random.Float( 40f, 55f ) - Hungry / 5.5f, 10f );
				PainAdd = Math.Min( PainAdd + 25f * (Hungry / 45f), 150f );
				ply?.Notify( "I'm starving...", ZNotifyTone.Warn, 4f, "hungry", 25f );
				if ( Hungry > 80f )
				{
					Stomach = Math.Min( Stomach + 0.1f, 1f );
					if ( Stomach > 0.85f && Heart < 0.3f ) Heart = Math.Min( Heart + 0.1f, 1f );
					if ( Heart >= 0.3f )
					{
						O2Regen = 0f;
						LastDeathCause = "Starvation";
					}
				}
			}
		}
		else if ( Hungry > 0f )
		{
			Hungry = Math.Clamp( Hungry - dt * 2f, 0f, 100f );
		}

		if ( (Intestines > 0.5f || Stomach > 0.5f) && !Otrub && Satiety > 1f && Time.Now >= _nextStomachPain )
		{
			_nextStomachPain = Time.Now + Game.Random.Float( 20f, 45f );
			PainAdd = Math.Min( PainAdd + 20f, 150f );
			ply?.Notify( "My stomach is tearing apart...", ZNotifyTone.Danger, 4f );
			BroadcastPainVocal( ply, GetVisualCenter() + Vector3.Up * 16f, 0.72f );
		}

		if ( Satiety > 0f )
		{
			Satiety = Math.Clamp( Satiety - dt * 0.5f, 0f, 100f );
			if ( Blood < 5000f ) Blood = Math.Min( Blood + dt * (Satiety / 10f), 5000f );
			_regenHpAccum += dt * Satiety / 100f;
			if ( _regenHpAccum >= 1f )
			{
				_regenHpAccum = 0f;
				if ( Health < MaxHealth ) Health = Math.Min( Health + 1f, MaxHealth );
			}
		}
	}

	private void TickPulseAndFear( float dt, ZPlayer ply )
	{
		float heart = 1f - Heart;
		float brain = Math.Clamp( 1f - BrainNorm * 1.5f, 0f, 1f );
		float o2k = ZMath.HalfValue2( O2, O2Range, 0.5f );

		float pulse = Pulse;
		float target = Alive ? 70f : 0f;
		pulse = ZMath.Approach( pulse, target, dt * 2f );
		float k = heart * o2k * Math.Clamp( (Blood - 1000f) / 4000f, 0f, 1f ) * brain * (HeartStop ? 0.1f : 1f);
		target *= k * ZMath.Remap( Temperature, 28f, 36.7f, 0.5f, 1f );
		pulse = ZMath.Approach( pulse, target, heart <= 0.01f ? dt * 10f : dt * 5f );
		if ( Pulse != pulse )
			Pulse = pulse;

		float hb = pulse < 70f ? (70f + (70f - pulse) * 4f) : pulse;
		bool runOrExh = Analgesia < 1f && (StaminaSub > 0f || Stamina < StaminaMax * 0.66f);
		float baseTarget = Math.Max( hb - 10f, runOrExh ? ((1f - Math.Min( 1f, Stamina / Math.Max( StaminaMax, 1f ) )) * 110f + 90f) : 60f );
		float heartbeat = ZMath.Approach( Heartbeat, baseTarget, runOrExh ? dt * 15f : dt * 2f );

		bool suiciding = ply?.Weapons?.IsSuiciding ?? false;
		hb += (suiciding ? 50f : 0f)
			+ 40f * Math.Max( 0f, Fear )
			+ Math.Clamp( Shock, 0f, 40f )
			+ (Math.Clamp( Pain, 40f, 80f ) - 40f)
			+ 40f * Math.Min( Adrenaline, 3f )
			- 40f * Math.Min( Analgesia / 2.5f, 1f )
			+ 100f * ZMath.Remap( Temperature, 40f, 42f, 0f, 1f )
			- 160f * (1f - ZMath.Remap( Temperature, 28f, 36.7f, 0f, 1f ));
		heartbeat = ZMath.Approach( heartbeat, Math.Max( 0f, hb ), hb > heartbeat ? dt * 5f : dt * 3f );

		if ( heartbeat > 300f || pulse < 10f || BrainNorm >= 0.6f || Temperature < 28f || Temperature > 42f )
		{
			if ( !HeartStop )
			{
				HeartStopTime = Time.Now;
				HeartStop = true;
			}
		}

		if ( HeartStop )
		{
			heartbeat = 0f;
			if ( Adrenaline > 0f && Time.Now >= _nextDefibRoll && BrainNorm < 0.6f && Heart < 0.99f && Temperature >= 28f && Temperature <= 42f )
			{
				_nextDefibRoll = Time.Now + 0.1f;
				float chance = Math.Clamp( Adrenaline * 25f, 0f, 25f );
				if ( Game.Random.Float( 0f, 100f ) < chance )
				{
					// Exact sv_pulse.lua:81,108: clears HeartStop; sustains beat once CPR raises Pulse >= 10
					HeartStop = false;
					if ( pulse >= 10f )
					{
						HeartStopTime = 0f;
						ply?.Notify( "My heart just kicked back in!", ZNotifyTone.Good, 4f );
					}
				}
			}
			// Agonal breathing after 30s of cardiac arrest while unconscious (sv_pulse.lua:123-128)
			if ( Alive && Otrub && HeartStopTime > 0f && Time.Now > HeartStopTime + 30f && Time.Now >= _nextAgonalBreath )
			{
				_nextAgonalBreath = Time.Now + Game.Random.Float( 25f, 35f );
				BroadcastRandomOrgSound( AgonalBreaths, ZSounds.Gasp, GetVisualCenter() + Vector3.Up * 16f, 0.72f, 0.95f, 1.05f, 900f );
			}
		}
		else
		{
			HeartStopTime = 0f;
			LastHeartbeatTime = Time.Now;
		}
		if ( Heartbeat != heartbeat )
			Heartbeat = heartbeat;

		// Fear (exact sv_pulse.lua:71-76)
		bool gainFear = Pain > 30f || Blood < 3000f || BleedRate > 1f;
		FearAdd = Math.Clamp( FearAdd, 0f, 3f );
		float fear = Fear;
		if ( Otrub ) fear = ZMath.Approach( fear, 0f, dt * 0.5f );
		else if ( FearAdd > 0f ) fear = ZMath.Approach( fear, 1f, (fear < 0f ? dt * 5f : dt / 5f) * FearAdd );
		else fear = ZMath.Approach( fear, -1f, fear <= 0f ? dt / 240f : dt / 50f );
		FearAdd = ZMath.Approach( FearAdd, 0f, gainFear ? dt : dt / 4.9f );
		if ( gainFear ) FearAdd = ZMath.Approach( FearAdd, 1f, dt / 5f );
		if ( Temperature < 34f || Temperature > 38f || Blood < 4000f || Pain > 20f )
			fear = Math.Max( fear, 0f );
		if ( Fear != fear )
			Fear = fear;
	}

	private void TickTemperature( ZPlayer ply )
	{
		if ( _pendingHeatVomitAt > 0f && Time.Now >= _pendingHeatVomitAt )
		{
			_pendingHeatVomitAt = 0f;
			if ( Alive ) TriggerVomit( ply, bloody: true );
		}

		if ( !ZConVars.TemperatureSystem || NoFreeze || Time.Now < _nextTempTick || !Scene.IsValid() ) return;
		_nextTempTick = Time.Now + 0.5f;
		const float dt = 0.5f;

		float ambient = ZGameManager.Current?.AmbientTemperature ?? 20f;
		var pos = GetVisualCenter();
		// Check roof overhead -> indoors = 20°C (sv_util.lua:1612-1648), cached while player stays within 24u
		if ( Time.Now >= _nextSkyTraceAt || pos.DistanceSquared( _lastSkyTracePos ) > 24f * 24f )
		{
			_lastSkyTracePos = pos;
			_nextSkyTraceAt = Time.Now + 2.5f;
			var skyTr = Scene.Trace.Ray( pos + Vector3.Up * 15f, pos + Vector3.Up * 2048f )
				.WithoutTags( "player", "ragdoll", "effect", "trigger" ).Run();
			_cachedIndoors = skyTr.Hit;
		}
		bool indoors = _cachedIndoors;
		float envTemp = indoors ? 20f : ambient;

		float warming = StaminaSub > 0f ? 0.5f : 0f;
		var fires = ZFireZone.GetAllInScene( Scene );
		for ( int i = 0; i < fires.Count; i++ )
		{
			var fire = fires[i];
			if ( fire.IsValid() && fire.WorldPosition.DistanceSquared( pos ) <= 260f * 260f )
				warming += 1.8f;
		}
		if ( IsOnFire ) warming += 5f;
		envTemp += warming * 5f;
		bool freezing = envTemp < 0f;

		float changeRate = dt / 30f;
		if ( envTemp < -20f ) changeRate *= MathF.Abs( envTemp ) * 0.1f;
		if ( envTemp > 25f ) changeRate *= Math.Clamp( (HeatBuff - 30f) / 60f, 1f, 2f );

		if ( HeatBuff > 0f ) envTemp = Math.Max( 20f, envTemp );
		if ( HeatBuff < 30f && Temperature < 30f ) envTemp = Math.Min( -20f, envTemp );

		NeededTemp = Math.Clamp( 37f * (Pulse / 45f), 35f, 36.7f );
		float targetBody = Math.Clamp( ZMath.Remap( envTemp, -20f, 20f, 27f, NeededTemp, clamp: false ), 20f, 45f );
		float nextTemp = ZMath.Approach( Temperature, targetBody, changeRate );
		if ( Temperature != nextTemp )
			Temperature = nextTemp;

		HeatBuff = ZMath.Approach( HeatBuff, freezing ? -30f : 30f, dt );
		HeatBuff = ZMath.Approach( HeatBuff, 120f, dt * Math.Clamp( warming, 0f, 4f ) );

		// Cold vocals < 36°C (sv_util.lua:1683-1691) & cold cough/sneeze 24..35°C (sv_random_event.lua:82-91)
		if ( Alive && !Otrub && ply is not null && ply.PlayerClass != ZPlayerClassId.Gordon && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie )
		{
			if ( Temperature < 36f )
			{
				if ( _nextFreezeVocal <= 0f ) _nextFreezeVocal = Time.Now + Game.Random.Float( 5f, 15f );
				else if ( Time.Now >= _nextFreezeVocal )
				{
					_nextFreezeVocal = Time.Now + Game.Random.Float( 10f, 35f );
					BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleFreezing : MaleFreezing, "", pos + Vector3.Up * 16f, 0.72f, 0.96f, 1.04f, 1000f );
				}
			}
			if ( Temperature > 24f && Temperature < 35f && Time.Now >= _nextColdEvent )
			{
				float minCd = ZMath.Remap( Temperature, 35f, 24f, 60f, 15f );
				float maxCd = ZMath.Remap( Temperature, 35f, 24f, 120f, 30f );
				_nextColdEvent = Time.Now + Game.Random.Float( minCd, maxCd );
				TriggerRandomOrganismEvent( ply, Game.Random.Int( 0, 1 ) == 0 ? 0 : 4 );
			}
		}

		// Heatstroke vomit > 40°C with 3s delay (sv_util.lua:1700-1711)
		if ( Temperature > 40f )
		{
			if ( _nextHeatVomit <= 0f ) _nextHeatVomit = Time.Now + Game.Random.Float( 35f, 75f );
			else if ( Time.Now >= _nextHeatVomit )
			{
				_nextHeatVomit = Time.Now + Game.Random.Float( 35f, 75f );
				ply?.Notify( "It's way too hot... I'm going to be sick...", ZNotifyTone.Danger, 4f, "heatvomit", 20f );
				_pendingHeatVomitAt = Time.Now + 3f;
			}
		}

		if ( Time.Now >= _nextTempPain )
		{
			_nextTempPain = Time.Now + 0.5f;
			if ( Temperature < 35f ) PainAdd = Math.Min( PainAdd + Game.Random.Float( 0f, 1f ) * ((35f - Temperature) / 35f * 4f + 1f), 150f );
			else if ( Temperature > 38f && !Otrub ) PainAdd = Math.Min( PainAdd + Game.Random.Float( 0.5f, 1f ) * ((Temperature - 38f) / 38f * 6f + 1f), 150f );
		}
	}

	private void TickPoisons( float dt, ZPlayer ply )
	{
		float now = Time.Now;
		bool isChemist = ply?.PlayerData?.TraitorSubRole == ZTraitorSubRole.Chemist;
		bool isCook = ply?.PlayerData?.Profession == ZProfession.Cook;

		if ( Poison3Start <= 0f && PoisonKcnStart <= 0f )
			CookCyanideWarned = false;

		if ( isChemist )
		{
			bool exposed = Poison3Start > 0f || PoisonKcnPotency > 0f || Poison2Start > 0f;
			if ( exposed && ChemistResistance > 0f )
			{
				ChemistResistance = Math.Max( 0f, ChemistResistance - dt * 0.08f );
				if ( Poison3Start > 0f ) Poison3Start += dt * 1.0f;
				if ( PoisonKcnPotency > 0f )
				{
					PoisonKcnPotency = Math.Max( 0f, PoisonKcnPotency - dt * 0.5f );
					if ( PoisonKcnPotency <= 0f ) PoisonKcnStart = 0f;
				}
				if ( Poison2Start > 0f ) Poison2Start += dt * 0.5f;
			}
			else if ( !exposed )
			{
				ChemistResistance = Math.Min( 1f, ChemistResistance + dt * 0.04f );
			}
		}

		// Cook 4s early cyanide smell warning
		if ( isCook && !CookCyanideWarned && ((Poison3Start > 0f && now - Poison3Start >= 4f) || (PoisonKcnStart > 0f && now - PoisonKcnStart >= 4f)) )
		{
			CookCyanideWarned = true;
			ply.Notify( "It smells like almonds in here... Perfume, perhaps?", ZNotifyTone.Warn, 5f );
		}
		void HandleStandardPoison( ref float start, ref bool warned, float warnDelay, string label )
		{
			if ( start <= 0f ) return;
			float elapsed = now - start;
			if ( !warned && elapsed >= warnDelay )
			{
				warned = true;
				ply?.Notify( "My throat feels tight... can't catch my breath...", ZNotifyTone.Danger, 5f );
				BroadcastRandomOrgSound( ply?.IsFemaleModel == true ? FemaleWheezes : MaleWheezes, ZSounds.Gasp, GetVisualCenter() + Vector3.Up * 16f, 0.75f, 0.95f, 1.05f, 1100f );
			}
			if ( elapsed >= 30f )
			{
				O2Regen = 0f;
				LastDeathCause = label;
			}
		}

		HandleStandardPoison( ref Poison1Start, ref Poison1Warned, 20f, "Tetrodotoxin poisoning" );
		HandleStandardPoison( ref Poison2Start, ref Poison2Warned, 15f, "VX nerve agent poisoning" );
		HandleStandardPoison( ref Poison3Start, ref Poison3Warned, 20f, "Hydrogen cyanide (HCN) poisoning" );
		HandleStandardPoison( ref Poison4Start, ref Poison4Warned, 20f, "Curare poisoning" );

		if ( PoisonKcnStart > 0f && PoisonKcnPotency > 0f )
		{
			float p = Math.Max( SafeFinite( PoisonKcnPotency, 0.01f ), 0.01f );
			float e = now - PoisonKcnStart;
			if ( e > 20f / p && now >= _nextKcnMoan )
			{
				_nextKcnMoan = now + Math.Max( 5f / p, 1f );
				ply?.Notify( "I taste bitter almonds... burning inside...", ZNotifyTone.Danger, 4f );
				if ( !Otrub && ply is not null )
					BroadcastRandomOrgSound( ply.IsFemaleModel ? FemalePains : ZGModAssets.MalePains, ZSounds.Gasp, GetVisualCenter() + Vector3.Up * 16f, 0.72f, 0.92f, 1.05f, 1000f );
			}
			if ( e > 22f / p )
			{
				Stamina = Math.Min( Stamina, 50f / p );
				O2 = Math.Min( O2, O2Range / p );
				Disorientation = Math.Clamp( Math.Max( Disorientation, 10f * p ), 0f, 10f );
			}
			if ( e > 90f / p )
			{
				O2Regen = 0f;
				LastDeathCause = "Potassium cyanide (KCN) poisoning";
			}
		}
	}

	private void TickStimulantsAndInfection( float dt, ZPlayer ply )
	{
		if ( Berserk > 0f && _berserkStartTime <= 0f ) _berserkStartTime = Time.Now;
		if ( Berserk <= 0f ) { _berserkStartTime = 0f; if ( BerserkActive ) BerserkActive = false; }
		else if ( Time.Now - _berserkStartTime >= 3.95f && !BerserkActive ) BerserkActive = true;

		if ( Berserk > 0f ) Berserk = ZMath.Approach( Berserk, 0f, dt / 60f );
		if ( Noradrenaline > 0f ) Noradrenaline = ZMath.Approach( Noradrenaline, 0f, dt / 45f );
		bool nextNorad = Noradrenaline > 0.0001f;
		if ( NoradrenalineActive != nextNorad ) NoradrenalineActive = nextNorad;

		if ( BerserkActive )
		{
			if ( ply is not null && !Otrub && Time.Now >= _nextBerserkLaugh )
			{
				_nextBerserkLaugh = Time.Now + Game.Random.Float( 14f, 28f );
				BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleLaughs : MaleLaughs, "", GetVisualCenter() + Vector3.Up * 18f, 0.85f, 0.94f, 1.06f, 1800f );
			}
			// Berserk high-speed ramming (sv_berserk.lua:1-24)
			if ( ply is not null && !(ply.Fake?.IsFaked ?? false) && ply.Controller.IsValid() && Scene.IsValid() )
			{
				var vel2D = ply.Controller.Velocity.WithZ( 0f );
				float vel2DSqr = vel2D.LengthSquared;
				if ( vel2DSqr > 100000f )
				{
					float forceScale = vel2DSqr / 800000f;
					var myPos = ply.WorldPosition;
					var players = ZPlayer.GetAllInScene( Scene );
					for ( int i = 0; i < players.Count; i++ )
					{
						var other = players[i];
						if ( !other.IsValid() || other == ply || !other.Organism.IsValid() || !other.Organism.Alive ) continue;
						var delta = other.WorldPosition - myPos;
						if ( delta.LengthSquared > 64f * 64f || delta.LengthSquared < 0.01f ) continue;
						var pushDir = delta.Normal;
						other.AddCameraPunch( new Angles( -5f, 0f, 0f ) );
						if ( other.Fake?.IsFaked == true )
							other.Fake.QueueBoneForce( "pelvis", pushDir * (500f * forceScale), 0.15f );
						else if ( other.Controller.IsValid() && other.Controller.Body.IsValid() )
							other.Controller.Body.Velocity += pushDir * (500f * forceScale);
					}
					foreach ( var rb in Scene.GetAllComponents<Rigidbody>() )
					{
						if ( !rb.IsValid() || rb.MotionEnabled == false ) continue;
						if ( rb.GameObject.GetComponentInParent<ZPlayer>().IsValid() ) continue;
						var delta = rb.WorldPosition - myPos;
						if ( delta.LengthSquared > 64f * 64f || delta.LengthSquared < 0.01f ) continue;
						rb.ApplyImpulse( delta.Normal * (500f * forceScale * rb.Mass) );
					}
				}
			}
			Blood = ZMath.Approach( Blood, 5000f, dt * 60f );
			InternalBleed = ZMath.Approach( InternalBleed, 0f, dt * 10f );
			for ( int i = Wounds.Count - 1; i >= 0; i-- )
			{
				Wounds[i].Size = Math.Max( Wounds[i].Size - dt * 10f, 0f );
				if ( Wounds[i].Size <= 0.001f ) Wounds.RemoveAt( i );
			}
			for ( int i = ArterialWounds.Count - 1; i >= 0; i-- )
			{
				ArterialWounds[i].Size = Math.Max( ArterialWounds[i].Size - dt * 10f, 0f );
				if ( ArterialWounds[i].Size <= 0.001f )
				{
					ClearArteryFlag( ArterialWounds[i].ArteryKey );
					ArterialWounds.RemoveAt( i );
				}
			}
			WoundCount = Wounds.Count;
			ArterialCount = ArterialWounds.Count;
			Pain = ZMath.Approach( Pain, 0f, dt * 10f );
			AvgPain = ZMath.Approach( AvgPain, 0f, dt * 10f );
			PainAdd = ZMath.Approach( PainAdd, 0f, dt * 10f );
			Shock = ZMath.Approach( Shock, 0f, dt * 10f );
			Immobilization = ZMath.Approach( Immobilization, 0f, dt * 10f );
			Disorientation = ZMath.Approach( Disorientation, 0f, dt * 10f );
			Hungry = 0f;
			LungsFunction = true;
			HeartStop = false;
			HeartStopTime = 0f;
			float r = dt / 120f * Berserk;
			if ( !LLegAmputated ) LLeg = ZMath.Approach( LLeg, 0f, r );
			if ( !RLegAmputated ) RLeg = ZMath.Approach( RLeg, 0f, r );
			if ( !LArmAmputated ) LArm = ZMath.Approach( LArm, 0f, r );
			if ( !RArmAmputated ) RArm = ZMath.Approach( RArm, 0f, r );
			Chest = ZMath.Approach( Chest, 0f, r );
			Pelvis = ZMath.Approach( Pelvis, 0f, r );
			Spine1 = ZMath.Approach( Spine1, 0f, r );
			Spine2 = ZMath.Approach( Spine2, 0f, r );
			Spine3 = ZMath.Approach( Spine3, 0f, r );
			Skull = ZMath.Approach( Skull, 0f, r );
			Liver = ZMath.Approach( Liver, 0f, r );
			Intestines = ZMath.Approach( Intestines, 0f, r );
			Heart = ZMath.Approach( Heart, 0f, r );
			Stomach = ZMath.Approach( Stomach, 0f, r );
			LungLDamage = ZMath.Approach( LungLDamage, 0f, r );
			LungRDamage = ZMath.Approach( LungRDamage, 0f, r );
			LungLPuncture = ZMath.Approach( LungLPuncture, 0f, r );
			LungRPuncture = ZMath.Approach( LungRPuncture, 0f, r );
			Brain = ZMath.Approach( Brain, 0f, r );
		}

		if ( NoradrenalineActive )
		{
			float r = dt / 60f * Noradrenaline;
			LungLDamage = ZMath.Approach( LungLDamage, 0f, r );
			LungRDamage = ZMath.Approach( LungRDamage, 0f, r );
			LungLPuncture = ZMath.Approach( LungLPuncture, 0f, r );
			LungRPuncture = ZMath.Approach( LungRPuncture, 0f, r );
			Hungry = 0f;
			Pain = ZMath.Approach( Pain, 0f, r * 10f );
			AvgPain = ZMath.Approach( AvgPain, 0f, r * 10f );
			PainAdd = ZMath.Approach( PainAdd, 0f, r * 10f );
			Shock = ZMath.Approach( Shock, 0f, r * 10f );
			Immobilization = ZMath.Approach( Immobilization, 0f, r * 10f );
			Disorientation = ZMath.Approach( Disorientation, 0f, r * 10f );
			Adrenaline = ZMath.Approach( Adrenaline, 5f, r * 100f );
			Analgesia = ZMath.Approach( Analgesia, 1f, r * 10f );
			Pulse = ZMath.Approach( Pulse, 70f, r * 10f );
			Heartbeat = ZMath.Approach( Heartbeat, 220f, r * 10f );
			LungsFunction = true;
			HeartStop = false;
			HeartStopTime = 0f;
			if ( Noradrenaline > 2f ) Brain = ZMath.Approach( Brain, 0.3f, dt / 60f );
		}

		if ( FurryInfected && ply?.PlayerClass != ZPlayerClassId.Furry )
		{
			Assimilated = ZMath.Approach( Assimilated, 1f, dt / 30f * Pulse / 70f );
			if ( Assimilated >= 1f )
			{
				Assimilated = 0f;
				FurryInfected = false;
				ply?.ConvertToInfected();
			}
		}
		else if ( !IsLightStunned )
		{
			Assimilated = ZMath.Approach( Assimilated, 0f, dt / 10f * Pulse / 70f );
		}
	}

	private void TickFire( float dt, ZPlayer ply )
	{
		if ( !IsOnFire ) return;
		Burns++;
		PainAdd = Math.Min( PainAdd + 6f * dt, 150f );
		LungLDamage = Math.Min( LungLDamage + 0.004f * dt, 1f );
		LungRDamage = Math.Min( LungRDamage + 0.004f * dt, 1f );
		Health = Math.Max( Health - 3.5f * dt, 1f );
		if ( Alive && !Otrub && ply is not null && Time.Now >= _nextBurnVocal && ply.PlayerClass != ZPlayerClassId.Gordon && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie )
		{
			_nextBurnVocal = Time.Now + Game.Random.Float( 2.2f, 4.2f );
			BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleBurns : MaleBurns, "", GetVisualCenter() + Vector3.Up * 18f, 0.90f, 0.95f, 1.05f, 2000f );
		}
	}

	private void TickLowKarma( ZPlayer ply, ref bool needFake )
	{
		if ( ply?.PlayerData is null || Otrub ) return;
		float karma = ply.PlayerData.Karma;

		// Active 15s epileptic seizure shaking (sv_guilt.lua:316-357)
		if ( _seizureUntil > Time.Now )
		{
			needFake = true;
			float mul = Math.Clamp( (_seizureUntil - Time.Now) / 15f, 0f, 1f );
			if ( ply.Fake?.IsFaked == true && mul > 0f )
			{
				var bone = Game.Random.FromArray( SeizureBones );
				ply.Fake.QueueBoneForce( bone, ZMath.VectorRand( -750f * mul, 750f * mul ), 0.15f );
			}
			return;
		}

		if ( Time.Now < _nextSeizureRoll ) return;
		_nextSeizureRoll = Time.Now + 1f;
		if ( karma < 50f )
		{
			float denom = Math.Clamp( karma, 20f, 100f ) * 30f; // equivalent to 10Hz karma*300
			if ( Game.Random.Float( 0f, denom ) < 1f )
			{
				_seizureUntil = Time.Now + 15f;
				needFake = true;
				StunPlayer( 2f );
				ply.Notify( Game.Random.FromArray( SeizureMessages ), ZNotifyTone.Danger, 8f, "seizure", 16f );
			}
		}
		if ( karma < 35f && Game.Random.Int( 1, 200 ) == 1 )
		{
			TriggerVomit( ply, true );
		}
	}

	private void TickRandomEvents( ZPlayer ply )
	{
		if ( ply is null || !Alive || Otrub ) return;
		if ( ply.PlayerClass is ZPlayerClassId.Combine or ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Gordon ) return;
		if ( _nextRandomEvent <= 0f ) { _nextRandomEvent = Time.Now + Game.Random.Float( 120f, 320f ); return; }
		if ( Time.Now < _nextRandomEvent ) return;
		_nextRandomEvent = Time.Now + Game.Random.Float( 120f, 320f );
		TriggerRandomOrganismEvent( ply, Game.Random.Int( 0, 4 ) );
	}

	private void TriggerRandomOrganismEvent( ZPlayer ply, int kind )
	{
		if ( ply is null || !Alive || Otrub || ply.Fake?.IsFaked == true ) return;
		var pos = ply.GetEyeTransform().Position;
		float pitchShift = ply.PlayerClass == ZPlayerClassId.Furry ? 0.20f : 0f;
		switch ( kind )
		{
			case 0: // Sneeze (sv_random_event.lua:9-17)
				BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleSneezes : MaleSneezes, "", pos, 0.78f, 0.98f + pitchShift, 1.02f + pitchShift, 1300f );
				ply.AddCameraPunch( new Angles( 4f, 0f, 0f ) );
				break;
			case 1: // Hungry rumble (sv_random_event.lua:18-20)
				BroadcastRandomOrgSound( HungrySfx, "", GetVisualCenter(), 0.58f, 0.98f + pitchShift, 1.02f + pitchShift, 800f );
				break;
			case 2: // Burp (sv_random_event.lua:21-28)
				BroadcastOrgSound( SndBurp, "", pos, 0.65f, 1f + pitchShift, 900f );
				ply.AddCameraPunch( ZMath.AngleRand( -0.8f, 0.8f ) );
				break;
			case 3: // Fart (sv_random_event.lua:29-37)
				BroadcastOrgSound( SndFart, "", GetVisualCenter(), 0.65f, 1f, 900f );
				ply.AddCameraPunch( ZMath.AngleRand( -0.4f, 0.4f ) );
				break;
			case 4: // Cough (sv_random_event.lua:38-46)
				BroadcastRandomOrgSound( ply.IsFemaleModel ? FemaleCoughs : ZGModAssets.MaleCoughs, "", pos, 0.78f, 0.98f + pitchShift, 1.02f + pitchShift, 1300f );
				ply.AddCameraPunch( new Angles( 3f, 0f, 0f ) );
				break;
		}
	}

	public void AddNaturalAdrenaline( float amount )
	{
		if ( !float.IsFinite( amount ) || amount <= 0f || Otrub || AdrenalineAdd < 0f ) return;
		float take = Math.Min( AdrenalineStorage, amount );
		AdrenalineStorage -= take;
		Adrenaline = Math.Min( Adrenaline + take, 5f );
		NextAdrenalineRegen = Time.Now + 30f;
	}

	public void StunPlayer( float duration = 1f )
	{
		if ( GodMode || !float.IsFinite( duration ) || duration <= 0f ) return;
		StunUntil = Math.Max( StunUntil, Time.Now + duration );
		Player?.Fake?.EnterFake( involuntary: true );
	}

	public void LightStunPlayer( float duration = 1f )
	{
		if ( GodMode || !float.IsFinite( duration ) || duration <= 0f ) return;
		LightStunUntil = Math.Max( LightStunUntil, Time.Now + duration );
		Player?.Fake?.EnterFake( involuntary: true );
	}

	public bool CanFakeUp( out string reason )
	{
		reason = null;
		if ( !Alive ) { reason = "dead"; return false; }
		if ( Otrub ) { reason = "unconscious"; return false; }
		if ( NeedFakeFlag ) { reason = "incapacitated"; return false; }
		if ( Spine1 >= FakeSpine1 || Spine2 >= FakeSpine2 || Spine3 >= FakeSpine3 ) { reason = "My spine is broken..."; return false; }
		if ( LLeg >= 1f && RLeg >= 1f && Berserk <= 0.3f ) { reason = "Both my legs are broken..."; return false; }
		if ( (LLegAmputated || RLegAmputated) && Berserk <= 0.3f ) { reason = "I can't stand..."; return false; }
		if ( Blood < 2900f ) { reason = "Too dizzy... lost too much blood..."; return false; }
		if ( Consciousness <= 0.4f ) { reason = "Can't gather the strength..."; return false; }
		if ( _seizureUntil > Time.Now ) { reason = "seizure"; return false; }
		if ( StunUntil > Time.Now || LightStunUntil > Time.Now || TaseredUntil > Time.Now || FencingUntil > Time.Now ) { reason = "stunned"; return false; }
		return true;
	}

	public float FatalFallDeathAt { get; private set; } = -1f;
	public bool HasPendingFatalFall => FatalFallDeathAt > 0f;

	/// <summary>
	/// Schedules delayed fatal death from an extreme fall impact: victim collapses into ragdoll and stays alive for
	/// delaySeconds (default 10s) before dying of Fatal fall impact (external attacks can still finish them off;
	/// ResetOrganism / GodMode clears the countdown).
	/// </summary>
	public void ScheduleFatalFallDeath( float delaySeconds = 10f )
	{
		if ( !Networking.IsHost || !Alive || GodMode || Superfighter ) return;
		if ( FatalFallDeathAt > 0f ) return;
		FatalFallDeathAt = Time.Now + MathF.Max( delaySeconds, 0.1f );
		LastDeathCause = "Fatal fall impact";
		Player?.Fake?.EnterFake( involuntary: true );
		if ( !Otrub )
			Player?.Notify( "Everything is shattered... I can't hold on...", ZNotifyTone.Danger, 6f, "fatalfall", 15f );
	}

	public void KillOrganism( bool explodeHead = false )
	{
		if ( !Alive ) return;
		FatalFallDeathAt = -1f;
		Alive = false;
		Otrub = true;
		HeartStop = true;
		Heartbeat = 0f;
		Pulse = 0f;
		BurnUntil = FlashBlindUntil = TaseredUntil = VomitingUntil = TinnitusUntil = 0f;
		BurnRemaining = FlashBlindRemaining = TaserRemaining = VomitRemaining = TinnitusRemaining = 0f;
		bool headGone = explodeHead || HeadAmputated;
		if ( headGone ) HeadAmputated = true;
		Player?.HandleDeath( LastDeathCause, LastAttacker, LastAttackerWeapon, headGone );
	}

	public void ApplyTinnitus( float seconds )
	{
		if ( !float.IsFinite( seconds ) || seconds <= 0f ) return;
		// Exact cl_utility.lua:921: lply.tinnitus = CurTime() + time * 4 (Sordin only blocks shoot tinnitus)
		TinnitusUntil = Math.Max( TinnitusUntil, Time.Now + seconds * 4f );
	}

	public string GetDoctorReport( string name )
	{
		if ( CantCheckPulse ) return $"{name}: Unable to read vitals.";
		float o2Pct = Math.Clamp( O2 / MathF.Max( O2Range, 1f ) * 100f, 0f, 100f );
		var flags = new List<string>();
		if ( HeartStop ) flags.Add( "CARDIAC ARREST" );
		if ( ArterialCount > 0 ) flags.Add( $"{ArterialCount} ARTERIAL" );
		if ( WoundCount > 0 ) flags.Add( $"{WoundCount} wounds" );
		if ( InternalBleed > 0.4f ) flags.Add( "internal bleed" );
		if ( Pneumothorax > 0.05f ) flags.Add( "pneumothorax" );
		if ( LLeg >= 1f || RLeg >= 1f || LArm >= 1f || RArm >= 1f ) flags.Add( "fracture" );
		if ( Poison1Start > 0f || Poison2Start > 0f || Poison3Start > 0f || Poison4Start > 0f || PoisonKcnPotency > 0f ) flags.Add( "TOXIN" );
		if ( Analgesia > 1.5f ) flags.Add( "OPIOID OD" );
		string fs = flags.Count > 0 ? $" | {string.Join( ", ", flags )}" : " | Stable";
		return $"[MD] {name}: SpO2 {o2Pct:F0}% · HR {Heartbeat:F0} bpm · BP {Pulse:F0} · Blood {Blood:F0}ml ({ZMath.BloodTypeName( BloodType )}){fs}";
	}

	private void ClearArteryFlag( string key )
	{
		switch ( key )
		{
			case "arteria": ArteriaNeck = false; break;
			case "rarmartery": RArmArtery = false; break;
			case "larmartery": LArmArtery = false; break;
			case "rlegartery": RLegArtery = false; break;
			case "llegartery": LLegArtery = false; break;
		}
	}
}

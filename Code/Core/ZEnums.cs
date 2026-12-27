namespace ZCity;

[Flags]
public enum ZDamageType
{
	None = 0,
	Generic = 1 << 0,
	Bullet = 1 << 1,
	Buckshot = 1 << 2,
	Slash = 1 << 3,
	Club = 1 << 4,
	Blast = 1 << 5,
	Burn = 1 << 6,
	Crush = 1 << 7,
	Fall = 1 << 8,
	Vehicle = 1 << 9,
	Shock = 1 << 10,
	NerveGas = 1 << 11,
	Poison = 1 << 12,
	Acid = 1 << 13,
	Radiation = 1 << 14,
	Sniper = 1 << 15,
	Drown = 1 << 16,
	Dissolve = 1 << 17
}

public enum ZHitGroup
{
	Generic = 0,
	Head = 1,
	Chest = 2,
	Stomach = 3,
	LeftArm = 4,
	RightArm = 5,
	LeftLeg = 6,
	RightLeg = 7,
	Neck = 8,
	Pelvis = 9
}

public enum ZOrganType
{
	None,
	Skull,
	Jaw,
	Brain,
	Spine1,
	Spine2,
	Spine3,
	Chest,
	Pelvis,
	Heart,
	LungsL,
	LungsR,
	Trachea,
	Liver,
	Stomach,
	Intestines,
	Arteria,
	LArmArtery,
	RArmArtery,
	LLegArtery,
	RLegArtery,
	LArmUp,
	LArmDown,
	RArmUp,
	RArmDown,
	LLegUp,
	LLegDown,
	RLegUp,
	RLegDown
}

public enum ZArmorSlot
{
	Head = 0,
	Face = 1,
	Eyes = 2,
	Ears = 3,
	Torso = 4,
	Backpack = 5
}

public enum ZBloodType
{
	ONeg = 0,
	OPos = 1,
	ANeg = 2,
	APos = 3,
	BNeg = 4,
	BPos = 5,
	ABNeg = 6,
	ABPos = 7,
	CNeg = 8 // Pathowogen special donor type
}

public enum ZWeaponCategory
{
	Hands,
	Melee,
	Pistol,
	Revolver,
	SMG,
	Shotgun,
	Rifle,
	Carbine,
	Sniper,
	LMG,
	Launcher,
	Medicine,
	Consumable,
	Grenade,
	Explosive,
	Tool,
	Traitor
}

public enum ZFireMode
{
	Safe = 0,
	Semi = 1,
	Burst = 2,
	Auto = 3
}

public enum ZRoundState
{
	Waiting = 0,
	Preparing = 1,
	Active = 2,
	RoundEnd = 3,
	MapVote = 4
}

public enum ZGameModeId
{
	Homicide,
	TDM,
	CStrike,
	DM,
	Riot,
	GangWars,
	CrisisResponse,
	Defense,
	HL2DM,
	HomicideFear,
	Pathowogen,
	Superfighters,
	ScugArena,
	Coop,
	Sandbox
}

public enum ZHomicideSubMode
{
	Standard,
	StateOfEmergency,
	WildWest,
	GunFreeZone,
	Hardcore,
	TraitorDuo,
	Fear,
	SuicideLunatic,
	SuperMario
}

public enum ZRole
{
	None,
	Spectator,
	Innocent,
	Gunman,
	Sheriff,
	Traitor,
	Police,
	SWAT,
	NationalGuard,
	Terrorist,
	Rebel,
	Combine,
	Metrocop,
	Rioter,
	Bloodz,
	Groove,
	Fighter,
	Defender,
	Commander,
	Infected,
	Zombie,
	Stalker,
	Slugcat,
	Freeman,
	Grenadier,
	Sandbox
}

public enum ZTraitorSubRole
{
	Standard,
	Assassin,
	Bomber,
	Chemist,
	Infiltrator,
	Stalker
}

public enum ZProfession
{
	Civilian,
	Doctor,
	Medic,
	Cook,
	Engineer,
	Security,
	Worker,
	Journalist,
	Huntsman,
	Builder
}

public enum ZTeam
{
	None = 0,
	Neutral = 1,
	Innocent = 2,
	Traitor = 3,
	Police = 4,
	Terrorist = 5,
	Rebel = 6,
	Combine = 7,
	Bloodz = 8,
	Groove = 9,
	Rioter = 10,
	Infected = 11,
	Zombie = 12
}

public enum ZPlayerClassId
{
	Default,
	Police,
	SWAT,
	NationalGuard,
	Terrorist,
	Rebel,
	Refuge,
	Bloodz,
	Groove,
	Combine,
	Metrocop,
	Gordon,
	CommanderForces,
	HeadcrabZombie,
	Slugcat,
	Furry,
	Doctor
}

public enum ZSpawnKind
{
	Player,
	TeamA,
	TeamB,
	Police,
	Zombie,
	LootAny,
	LootWeapon,
	LootMed,
	LootArmor,
	LootFood,
	BombSiteA,
	BombSiteB,
	RiotRioter,
	RiotLaw,
	GangBloodz,
	GangGroove,
	CrisisSuspect,
	CrisisSwat,
	DefensePlayer,
	DefenseEnemy,
	Hl2Rebel,
	Hl2Combine,
	CoopPlayer,
	CoopEnemy
}

public enum ZSpectatorMode
{
	FreeCam,
	Chase,
	FirstPerson
}

public enum ZTimeOfDay
{
	OvercastDay,
	Sunrise,
	Dusk,
	Night,
	DarkFog
}

public enum ZDefenseSubMode
{
	Standard,
	Extended,
	Zombie
}

public enum ZNotifyTone
{
	Neutral,
	Warn,
	Danger,
	Good,
	Info,
	Traitor
}

public enum ZChatChannel
{
	Local,
	Global,
	Dead,
	Radio,
	Traitor,
	Team,
	System
}

public enum ZDislocationPart
{
	Leg = 1,
	Arm = 2,
	Jaw = 3
}

public enum ZBotState
{
	Idle,
	Patrol,
	Loot,
	Investigate,
	Chase,
	Combat,
	Flee,
	Heal,
	Ambush,
	PlantBomb,
	DefuseBomb
}

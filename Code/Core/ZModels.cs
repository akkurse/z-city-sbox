namespace ZCity;

/// <summary>
/// Verified built-in s&box asset paths (addons/content, addons/citizen, core, and local z_city Assets).
/// </summary>
public static class ZModels
{
	public const string Human = "models/citizen_human/human.vmdl";
	public const string Citizen = "models/citizen/citizen.vmdl";
	public const string FirstPersonArms = "weapons/shared/first_person/v_first_person_arms_human.vmdl";
	public const string Box = "models/dev/box.vmdl";
	public const string Sphere = "models/dev/sphere.vmdl";
	public const string Plane = "models/dev/plane.vmdl";

	// Weapons (verified worldmodels with +X forward muzzle attachment)
	public const string W_1911 = "weapons/1911/w_1911.vmdl";
	public const string W_Usp = "weapons/usp/w_usp.vmdl";
	public const string W_Magnum = "weapons/magnum/w_magnum.vmdl";
	public const string W_Mp5 = "weapons/mp5/w_mp5.vmdl";
	public const string W_M4a1 = "weapons/m4a1/w_m4a1.vmdl";
	public const string W_M700 = "weapons/m700/w_m700.vmdl";
	public const string W_Shotgun = "weapons/shotgun/w_spaghellim4.vmdl";
	public const string W_Crowbar = "weapons/crowbar/w_crowbar.vmdl";
	public const string W_Grenade = "weapons/grenade/w_he_grenade.vmdl";
	public const string W_Rpg = "weapons/rpg/w_recoillessrifle.vmdl";
	public const string W_Camera = "weapons/camera/camera_film.vmdl";

	// Ammo
	public const string AmmoPistol = "weapons/ammo/ammobox_pistol/ammobox_pistol.vmdl";
	public const string AmmoShotgun = "weapons/ammo/ammobox_shotgun/ammobox_shotgun.vmdl";
	public const string AmmoRocket = "weapons/ammo/ammobox_rocket/ammobox_rocket.vmdl";
	public const string Grenade40mm = "weapons/ammo/40mm_grenade/40mm_grenade.vmdl";
	public const string Missile = "weapons/ammo/missile/missile.vmdl";

	// Pickups / Items
	public const string Healthkit = "models/sbox/pickups/healthkit/healthkit.vmdl";
	public const string ColaCan = "models/sbox/kitchen/cola_can/cola_can.vmdl";
	public const string PackagedFood = "models/sbox/kitchen/packaged_food/can_long.vmdl";
	public const string Dynamite = "models/sbox/construction/dynamite/dynamite.vmdl";
	public const string FireExtinguisher = "models/sbox/industrial/fire_extinguisher/fire_extinguisher.vmdl";
	public const string GasCylinder = "models/sbox/industrial/gas_cylinder/gas_cylinder_01a.vmdl";
	public const string GasCylinderFat = "models/sbox/industrial/gas_cylinder_fat/gas_cylinder_fat.vmdl";
	public const string PetrolCan = "models/sbox/industrial/petrol_can/petrol_can_01.vmdl";
	public const string OilDrum = "models/sbox/warehouse/oil_drums/oil_drum_explosive.vmdl";
	public const string CardboardBox = "models/sbox/warehouse/cardboard_carton_01/cardboard_carton_01.vmdl";
	public const string WoodenCrate = "models/sbox/warehouse/woodencrates/woodencrate_01.vmdl";
	public const string ShippingContainer = "models/sbox/warehouse/shipping_container/shipping_container_01.vmdl";
	public const string ConcreteBarrier = "models/sbox/street/concrete_barrier/concrete_barrier.vmdl";
	public const string DoorWood = "models/sbox/doors/door_a/door_a.vmdl";
	public const string DoorMetal = "models/sbox/doors/door_metal_a/door_metal_a.vmdl";
	public const string DoorFrame = "models/sbox/doors/doorframes/doorframe_single.vmdl";
	public const string DoorFrameMetal = "models/sbox/doors/doorframes/doorframe_metal_single.vmdl";

	// Prefabs & VFX
	public const string FxMuzzleFlash = "prefabs/effects/default_muzzleflash.prefab";
	public const string FxBrassEject = "prefabs/effects/default_brasseject.prefab";
	public const string FxTracer = "prefabs/effects/default_tracer.prefab";
	public const string FxExplosion = "prefabs/engine/explosion_med.prefab";
	public const string FxScorch = "prefabs/engine/scorch.prefab";
	public const string FxFire = "particles/fire.prefab";
	public const string FxFlameBurst = "particles/flame_burst.prefab";
	public const string FxSmoke = "particles/smoke.prefab";
	public const string FxSparks = "particles/sparks_light.prefab";
	public const string FxSparksHeavy = "particles/sparks_heavy.prefab";

	public const string FxHitFlesh = "prefabs/surface/flesh_bullet.prefab";
	public const string FxHitMetal = "prefabs/surface/metal_bullet.prefab";
	public const string FxHitWood = "prefabs/surface/wood_bullet.prefab";
	public const string FxHitGlass = "prefabs/surface/glass_bullet.prefab";
	public const string FxHitPlaster = "prefabs/surface/plaster-bullet.prefab";
	public const string FxHitDirt = "prefabs/surface/dirt-bullet.prefab";
	public const string FxHitWater = "prefabs/effects/water/bullet.prefab";
	public const string FxHitCardboard = "prefabs/surface/cardboard-bullet.prefab";
	public const string FxHitCeramic = "prefabs/surface/ceramic-bullet.prefab";
	public const string FxHitFabric = "prefabs/surface/fabric_bullet.prefab";
	public const string FxHitPlastic = "prefabs/surface/plastic_bullet.prefab";
	public const string FxHitDefault = "prefabs/surface/default-bullet.prefab";
	public const string FxDecalDefault = "prefabs/surface/default-bullet-decal.prefab";
	public const string FxDecalMetal = "prefabs/surface/metal_bullet-decal.prefab";
	public const string FxDecalWood = "prefabs/surface/wood_bullet-decal.prefab";
	public const string FxDecalGlass = "prefabs/surface/glass_bullet-decal.prefab";
	public const string FxDecalFlesh = "prefabs/surface/flesh_bullet-decal.prefab";
	public const string FxDecalDirt = "prefabs/surface/dirt-bullet-decal.prefab";
	public const string FxDecalPlaster = "prefabs/surface/plaster-bullet-decal.prefab";
	public const string FxDecalCardboard = "prefabs/surface/cardboard-bullet-decal.prefab";
	public const string FxDecalCeramic = "prefabs/surface/ceramic-bullet-decal.prefab";
	public const string FxDecalFabric = "prefabs/surface/fabric_bullet-decal.prefab";
	public const string FxDecalPlastic = "prefabs/surface/plastic_bullet-decal.prefab";

	public static readonly string[] BloodDecals =
	[
		"decals/blood/blood_splatter_01.decal",
		"decals/blood/blood_splatter_02.decal",
		"decals/blood/blood_splatter_03.decal",
		"decals/blood/blood_splatter_04.decal"
	];

	// Skyboxes
	public const string SkyOvercast = "materials/skybox/skybox_overcast_01.vmat";
	public const string SkyOvercast2 = "materials/skybox/skybox_overcast_02.vmat";
	public const string SkySunrise = "materials/skybox/skybox_sunrise_01.vmat";
	public const string SkyDark = "materials/skybox/skybox_dark_01.vmat";
}

public static class ZSounds
{
	// Built-in weapon & world sounds
	public const string M4Shoot = "weapons/m4a1/sounds/m4a1_shoot.sound";
	public const string M4MagOut = "weapons/m4a1/sounds/reload/m4a1_mag_out.sound";
	public const string M4MagIn = "weapons/m4a1/sounds/reload/m4a1_mag_in.sound";
	public const string GunFoley = "weapons/m4a1/sounds/reload/gun_grab_foley.sound";
	public const string Mp5Shoot = "weapons/mp5/sounds/mp5_shoot.sound";
	public const string UspShoot = "weapons/usp/sounds/glock_shoot.sound";
	public const string PistolMagOut = "weapons/usp/sounds/reload/pistol_mag_out.sound";
	public const string PistolMagIn = "weapons/usp/sounds/reload/pistol_mag_in.sound";
	public const string RevolverShoot = "weapons/magnum/sounds/revolver_shoot.sound";
	public const string RevolverDry = "weapons/magnum/sounds/revolver_dry.sound";
	public const string RevolverOpen = "weapons/magnum/sounds/revolver_cylinder_open.sound";
	public const string RevolverInsert = "weapons/magnum/sounds/revolver_cylinder_insert.sound";
	public const string RevolverClose = "weapons/magnum/sounds/revolver_cylinder_close.sound";
	public const string CrowbarSwing = "weapons/crowbar/sounds/crowbar.swing.sound";
	public const string CrowbarHit = "weapons/crowbar/sounds/crowbar.hit.sound";
	public const string Explosion = "sounds/effects/explosion/explosion_small.sound";
	public const string FireLoop = "sounds/effects/fire/fire_burn_loop01.sound";
	public const string DoorOpen = "sounds/sbox/doors/door-open-wood.sound";
	public const string DoorClose = "sounds/sbox/doors/door-wood-close-end.sound";
	public const string ImpactFlesh = "sounds/impacts/bullets/impact-bullet-flesh.sound";
	public const string ImpactMetal = "sounds/impacts/bullets/impact-bullet-metal.sound";
	public const string ImpactWood = "sounds/impacts/bullets/impact-bullet-wood.sound";
	public const string ImpactConcrete = "sounds/impacts/bullets/impact-bullet-concrete.sound";
	public const string ImpactGlass = "sounds/impacts/bullets/impact-bullet-glass.sound";
	public const string MeleeFlesh = "sounds/impacts/melee/impact-melee-flesh.sound";
	public const string MeleeConcrete = "sounds/impacts/melee/impact-melee-concrete.sound";
	public const string MeleeMetal = "sounds/impacts/melee/impact-melee-metal.sound";
	public const string MeleeWood = "sounds/impacts/melee/impact-melee-wood.sound";
	public const string UiPress = "sounds/kenney/ui/ui.button.press.sound";
	public const string UiHover = "sounds/kenney/ui/ui.button.over.sound";
	public const string UiDeny = "sounds/kenney/ui/ui.button.deny.sound";
	public const string UseFail = "sounds/player_use_fail.sound";

	// Custom synthesized Z-City sounds
	public const string Heartbeat = "sounds/zcity/heartbeat.sound";
	public const string Tinnitus = "sounds/zcity/tinnitus.sound";
	public const string Flatline = "sounds/zcity/flatline.sound";
	public const string Gasp = "sounds/zcity/gasp.sound";
	public const string Bandage = "sounds/zcity/bandage.sound";
	public const string Inject = "sounds/zcity/inject.sound";
	public const string Tourniquet = "sounds/zcity/tourniquet.sound";
	public const string Pills = "sounds/zcity/pills.sound";
	public const string MagCheck = "sounds/zcity/mag_check.sound";
	public const string SafetyClick = "sounds/zcity/safety_click.sound";
	public const string DryFire = "sounds/zcity/dry_fire.sound";
	public const string BoneCrack = "sounds/zcity/bone_crack.sound";
	public const string TaserZap = "sounds/zcity/taser_zap.sound";
	public const string HandcuffClick = "sounds/zcity/handcuff_click.sound";
	public const string RadioBeep = "sounds/zcity/radio_beep.sound";
	public const string RoleReveal = "sounds/zcity/role_reveal.sound";
	public const string RoundEnd = "sounds/zcity/round_end.sound";
	public const string PoliceSiren = "sounds/zcity/police_siren.sound";
	public const string ShotgunShoot = "sounds/zcity/shotgun_shot.sound";
	public const string ShotgunPump = "sounds/zcity/shotgun_pump.sound";
	public const string SniperShoot = "sounds/zcity/sniper_shot.sound";
	public const string PistolHeavy = "sounds/zcity/pistol_heavy.sound";
	public const string SuppressedShoot = "sounds/zcity/suppressed_shot.sound";
	public const string KnifeSlash = "sounds/zcity/knife_slash.sound";
	public const string KnifeStab = "sounds/zcity/knife_stab.sound";
	public const string PinPull = "sounds/zcity/pin_pull.sound";
	public const string Flashbang = "sounds/zcity/flashbang.sound";
	public const string SmokeHiss = "sounds/zcity/smoke_hiss.sound";
	public const string MolotovBreak = "sounds/zcity/molotov_break.sound";
	public const string BombBeep = "sounds/zcity/beep_bomb.sound";
	public const string Zipper = "sounds/zcity/zipper.sound";
	public const string RagdollFall = "sounds/zcity/ragdoll_fall.sound";
	public const string EatDrink = "sounds/zcity/eat_drink.sound";
	public const string DoorKick = "sounds/zcity/door_kick.sound";
	public const string DoorLock = "sounds/zcity/door_lock.sound";
	public const string CprCompress = "sounds/zcity/cpr_compress.sound";
}

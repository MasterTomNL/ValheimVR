using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using Valve.VR;

namespace ValheimVR
{
    public enum MoveDirectionMode { Head, LeftHand }
    public enum HandSide { Left, Right }

    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.valheimvr";
        public const string Name = "ValheimVR";
        public const string Version = "0.9.4";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> RenderScale;
        internal static ConfigEntry<float> NearClip;
        internal static ConfigEntry<bool> HideHead;
        internal static ConfigEntry<float> HeightOffset;

        internal static ConfigEntry<bool> ForceGamepadMode;
        internal static ConfigEntry<MoveDirectionMode> MoveDirection;
        internal static ConfigEntry<bool> SnapTurn;
        internal static ConfigEntry<float> SnapTurnAngle;
        internal static ConfigEntry<float> SmoothTurnSpeed;
        internal static ConfigEntry<bool> RideStickSteers;
        internal static ConfigEntry<float> RideTurnSpeed;
        internal static ConfigEntry<float> RideReverseSpeed;
        internal static ConfigEntry<bool> StickHotbar;

        internal static ConfigEntry<bool> AimWithController;
        internal static ConfigEntry<HandSide> AimHand;
        internal static ConfigEntry<bool> SwingToAttack;
        internal static ConfigEntry<float> SwingSpeed;

        internal static ConfigEntry<float> UiDistance;
        internal static ConfigEntry<float> MirrorZoom;
        internal static ConfigEntry<SpectatorMode> Spectator;
        internal static ConfigEntry<float> SpectatorSmoothing, SpectatorFov, SpectatorDistance, SpectatorHeight, SpectatorSide;
        internal static ConfigEntry<float> UiInventoryDistance;
        internal static ConfigEntry<float> UiWidth;
        internal static ConfigEntry<float> UiMenuWidth;
        internal static ConfigEntry<float> UiMapWidth;
        internal static ConfigEntry<float> MapPlayerIconScale;
        internal static ConfigEntry<bool> MapTableOpensMap;
        internal static ConfigEntry<float> UiHeightOffset;
        internal static ConfigEntry<float> UiScrollSpeed;
        internal static ConfigEntry<float> HudFollowAngle;
        internal static ConfigEntry<float> MenuFollowAngle;
        internal static ConfigEntry<bool> MonitorPostProcessing;
        internal static ConfigEntry<bool> PerfLog;
        internal static ConfigEntry<bool> JoinLog;
        internal static ConfigEntry<float> ShadowDistance;
        internal static ConfigEntry<float> LodBias;
        internal static ConfigEntry<bool> EyeHDR;
        internal static ConfigEntry<bool> UseVRKeyboard;
        internal static ConfigEntry<Vector3> KeyboardOffset;
        internal static ConfigEntry<float> KeyboardWidth;
        internal static ConfigEntry<bool> SteamVRKeyboard;
        internal static ConfigEntry<bool> ShowBody;
        internal static ConfigEntry<bool> IKArms;
        internal static ConfigEntry<Vector3> IKHandRotationOffset;
        internal static ConfigEntry<bool> PhysicalBow;
        internal static ConfigEntry<float> BowDrawLength;
        internal static ConfigEntry<bool> HandBuilding;
        internal static ConfigEntry<bool> WristHud;
        internal static ConfigEntry<bool> WristHudWatch;
        internal static ConfigEntry<float> Vignette;
        internal static ConfigEntry<bool> HideChestArmor;
        internal static ConfigEntry<bool> HideTorso;
        internal static ConfigEntry<bool> HideBody;
        internal static ConfigEntry<bool> ShipTurnsView;
        internal static ConfigEntry<bool> ShipHudInView;
        internal static ConfigEntry<float> ShipHudDistance;
        internal static ConfigEntry<float> ShipHudSizeDistance;
        internal static ConfigEntry<float> ShipHudHeight;
        internal static ConfigEntry<float> ShipRudderScale;
        internal static ConfigEntry<float> ShipRudderRaise;
        internal static ConfigEntry<bool> WristPowerButton;
        internal static ConfigEntry<bool> WristQuickUse;
        internal static ConfigEntry<bool> WristBarNotches;
        internal static ConfigEntry<bool> WristBarNumbers;
        internal static ConfigEntry<bool> BodyShadow;
        internal static ConfigEntry<bool> ShowFeet;
        internal static ConfigEntry<bool> AutoEquipShield;
        internal static ConfigEntry<bool> InteractLaser;
        internal static ConfigEntry<bool> InteractWhileBuilding;
        internal static ConfigEntry<bool> OfferFromInventory;
        internal static ConfigEntry<bool> VRCinema;
        internal static ConfigEntry<float> CinemaWidth;
        internal static ConfigEntry<float> CinemaDistance;
        internal static ConfigEntry<float> MenuWindowGap;
        internal static ConfigEntry<bool> MinimapOnlyWhenLooking;
        internal static ConfigEntry<bool> VRHud;
        internal static ConfigEntry<bool> WristFood;
        internal static ConfigEntry<bool> WristStatusEffects;
        internal static ConfigEntry<int> WristStatusPerRow;
        internal static ConfigEntry<bool> WristHotbar;
        internal static ConfigEntry<bool> WristMinimap;
        internal static ConfigEntry<float> WristMinimapSize;
        internal static ConfigEntry<float> WristMinimapZoomOut;
        internal static ConfigEntry<Vector3> WristMinimapOffset;
        internal static ConfigEntry<bool> WristHudRound;
        internal static ConfigEntry<bool> WristAmmo;
        internal static ConfigEntry<bool> ShowAttackAnimations;
        internal static ConfigEntry<Vector3> BowRotationOffset;
        internal static ConfigEntry<Vector3> GrappleModelRotation;
        internal static ConfigEntry<bool> FlipSpears;
        internal static ConfigEntry<bool> SpearThrowGrip;
        internal static ConfigEntry<bool> AimReticle;
        internal static ConfigEntry<float> AimReticleOpacity;
        internal static ConfigEntry<bool> AutoCrouch;
        internal static ConfigEntry<float> AutoCrouchRatio;
        internal static ConfigEntry<bool> ShieldRaiseBlocks;
        internal static ConfigEntry<bool> PhysicalHits;
        internal static ConfigEntry<float> PhysicalHitSpeed;
        internal static ConfigEntry<float> PhysicalHitCooldown;
        internal static ConfigEntry<bool> MenuWeapons;
        internal static ConfigEntry<string> MenuWeaponList;
        internal static ConfigEntry<Vector3> MenuWeaponPosition;
        internal static ConfigEntry<Vector3> MenuWeaponRotation;
        internal static ConfigEntry<bool> MenuWeaponFire;
        internal static ConfigEntry<float> MenuWeaponSpeed;

        internal static ConfigEntry<bool> ShowHands;
        internal static ConfigEntry<Vector3> HandPositionOffset;
        internal static ConfigEntry<Vector3> HandRotationOffset;

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Enabled = Config.Bind("General", "Enabled", true, "Master switch. Set false to play flat.");

            RenderScale = Config.Bind("Rendering", "RenderScale", 1.0f, "Multiplier on SteamVR's recommended eye resolution.");
            NearClip = Config.Bind("Rendering", "NearClip", 0.05f, "Near clip plane of the eye cameras (metres).");
            HideHead = Config.Bind("Rendering", "HideHead", true, "Hide your character's head, helmet, hair and beard so they don't block your view (shadows stay).");
            HeightOffset = Config.Bind("Rendering", "HeightOffset", 0f, "Raise (+) or lower (-) your viewpoint relative to the character's eyes (metres).");

            ForceGamepadMode = Config.Bind("Input", "ForceGamepadMode", false,
                "Make Valheim think a gamepad is in use. Leave off: the laser pointer needs mouse mode.");
            MoveDirection = Config.Bind("Input", "MoveDirection", MoveDirectionMode.Head, "Left stick 'forward' follows your head or your left controller.");
            SnapTurn = Config.Bind("Input", "SnapTurn", true, "Right stick left/right: snap turn (true) or smooth turn (false).");
            SnapTurnAngle = Config.Bind("Input", "SnapTurnAngle", 30f, "Degrees per snap turn.");
            SmoothTurnSpeed = Config.Bind("Input", "SmoothTurnSpeed", 120f, "Degrees per second for smooth turning.");
            RideStickSteers = Config.Bind("Input", "RideStickSteers", true, "Riding (lox, ...): the left stick drives (forward/back) and steers (left/right) the animal, and your view turns with it, so you can look around freely. Off = vanilla: it goes where you look.");
            RideTurnSpeed = Config.Bind("Input", "RideTurnSpeed", 90f, "Degrees per second the left stick steers a ridden animal.");
            RideReverseSpeed = Config.Bind("Input", "RideReverseSpeed", 0.4f, "Riding: how fast the animal backs up when you pull the left stick back (fraction of its walk speed).");
            StickHotbar = Config.Bind("Input", "StickHotbar", true, "Right stick up/down cycles the hotbar (in game, when no menu is open).");

            AimWithController = Config.Bind("Combat", "AimWithController", true, "Bows, spears, magic and melee aim where your controller points instead of where you look.");
            AimHand = Config.Bind("Combat", "AimHand", HandSide.Right, "Controller used for aiming.");
            SwingToAttack = Config.Bind("Combat", "SwingToAttack", false, "Swinging the controller plays the normal attack animation (only used when PhysicalHits is off).");
            SwingSpeed = Config.Bind("Combat", "SwingSpeed", 2.5f, "Controller speed (m/s) that counts as a swing.");

            UiDistance = Config.Bind("UI", "Distance", 1.5f, "Distance of the menu/HUD panel (metres).");
            UiInventoryDistance = Config.Bind("UI", "InventoryDistance", 1.1f, "Distance of the panel while the inventory is open (metres); the inventory windows are also centred in front of you.");
            UiWidth = Config.Bind("UI", "Width", 1.9f, "Width of the menu/HUD panel (metres).");
            UiMenuWidth = Config.Bind("UI", "MenuWidth", 2.4f,
                "Width of the panel (metres) while a menu/inventory/map is open (bigger than Width, so the inventory is readable).");
            UiMapWidth = Config.Bind("UI", "MapWidth", 3.0f, "Width of the panel (metres) while the large map is open.");
            MapPlayerIconScale = Config.Bind("UI", "MapPlayerIconScale", 1.9f, "Size of your own arrow on the large map (1 = Valheim's size).");
            MapTableOpensMap = Config.Bind("UI", "MapTableOpensMap", true,
                "In a no-map world: using a cartography table opens the large map (without your own arrow).");
            UiHeightOffset = Config.Bind("UI", "HeightOffset", -0.15f, "Panel height relative to your eyes (metres).");
            UiScrollSpeed = Config.Bind("UI", "ScrollSpeed", 8f, "Right stick scroll speed while pointing at a menu.");
            HudFollowAngle = Config.Bind("UI", "HudFollowAngle", 50f, "In game, the HUD re-centres when you look further than this many degrees away from it.");

            MenuFollowAngle = Config.Bind("UI", "MenuFollowAngle", 90f, "In menus, the panel re-centres when you look further than this many degrees away from it.");
            MirrorZoom = Config.Bind("Rendering", "MirrorZoom", 1f, "Zoom of the game window on your monitor (1 = whole left-eye image). Higher shows the middle of your view bigger, e.g. for screenshots. F9 cycles 1x/1.5x/2x/3x in game. The headset is not affected.");
            Spectator = Config.Bind("Spectator", "Mode", ValheimVR.SpectatorMode.Off,
                "What the game window on your monitor shows (for recording/streaming; the headset is not affected). " +
                "Off = your left eye. Smooth = your view with head shake smoothed out and a level horizon. " +
                "ThirdPerson = a camera behind you that shows your whole character. F10 cycles in game. Smooth/ThirdPerson cost some GPU (one extra render).");
            SpectatorSmoothing = Config.Bind("Spectator", "Smoothing", 0.25f, "How slowly the monitor camera follows your head turns (seconds). Higher = calmer, but lags more.");
            SpectatorFov = Config.Bind("Spectator", "FieldOfView", 70f, "Vertical field of view of the monitor camera (degrees).");
            SpectatorDistance = Config.Bind("Spectator", "Distance", 2.2f, "ThirdPerson: how far behind your head the camera is (metres).");
            SpectatorHeight = Config.Bind("Spectator", "Height", 0.35f, "ThirdPerson: how far above your head the camera is (metres).");
            SpectatorSide = Config.Bind("Spectator", "Side", 0.5f, "ThirdPerson: sideways offset (metres, positive = over your right shoulder).");
            MonitorPostProcessing = Config.Bind("Rendering", "MonitorPostProcessing", false,
                "Keep Valheim's post-processing on the (invisible) flat game camera. Off saves GPU time; the headset view doesn't use it anyway.");
            PerfLog = Config.Bind("Debug", "PerfLog", false, "Log VR frame-rate statistics every 10 seconds.");
            JoinLog = Config.Bind("Debug", "JoinLog", false, "Log the steps of joining a crossplay server. Turn on when joining keeps timing out.");
            ShadowDistance = Config.Bind("Rendering", "ShadowDistance", 0f,
                "Shadow distance (metres) used for the headset view. 0 = use the game's setting. Shadows are drawn once per eye, so 40-60 is a big saving.");
            LodBias = Config.Bind("Rendering", "LodBias", 1.75f,
                "Distance detail for the headset view: multiplier on the game's LOD bias (its 'Draw distance'-style setting). Higher = trees, rocks and buildings " +
                "keep their (simpler, distant) models further away instead of popping in. Costs some GPU: 1.5-2.5 is a good range; 1 = same as flat screen.");
            EyeHDR = Config.Bind("Rendering", "EyeHDR", false, "Render the eyes in HDR. Costs GPU time and the eyes have no tonemapping anyway, so leave off.");

            UseVRKeyboard = Config.Bind("UI", "VRKeyboard", true, "Open a keyboard when you select a text field with the laser.");
            KeyboardOffset = Config.Bind("UI", "KeyboardOffset", new Vector3(0f, -0.55f, 0.75f), "Where the keyboard opens, from your head: right, up, forward (metres). Not used for SteamVR's keyboard.");
            KeyboardWidth = Config.Bind("UI", "KeyboardWidth", 0.85f, new ConfigDescription("Width of the keyboard (metres).", new AcceptableValueRange<float>(0.3f, 2f)));
            SteamVRKeyboard = Config.Bind("UI", "SteamVRKeyboard", false, "Use SteamVR's keyboard instead of the mod's own. SteamVR 2.19.7 no longer passes the keys you type to the game.");

            ShowBody = Config.Bind("Body", "ShowBody", true, "Show your own character (the game normally hides it in first person). Weapons are drawn by the game in its hands.");
            IKArms = Config.Bind("Body", "IKArms", true, "Move the character's arms (and whatever they hold) to your controllers.");
            IKHandRotationOffset = Config.Bind("Body", "IKHandRotationOffset", new Vector3(35f, 0f, 0f),
                "Rotation of the character's hands relative to the controllers (Euler degrees). Raise X if weapons lean back towards you, lower it if they point too far forward.");
            HideChestArmor = Config.Bind("Body", "HideChestArmor", true, "Don't draw your chest armour and cape (they block the view); their shadows stay.");
            VRHud = Config.Bind("UI", "VRHud", true, "Move HUD elements onto your arms and hide the flat health/stamina bars (master switch for the options below).");
            WristFood = Config.Bind("UI", "WristFood", true, "Eaten foods as icons with their time left on your right-wrist watch, under the quick-use food/potion buttons.");
            WristStatusEffects = Config.Bind("UI", "WristStatusEffects", true,
                "Status effect icons (buffs/debuffs) on your left wrist, under the food/hotbar.");
            WristStatusPerRow = Config.Bind("UI", "WristStatusPerRow", 5, "How many status effect icons fit on one row on your wrist before a new row starts.");
            WristHotbar = Config.Bind("UI", "WristHotbar", false, "Show the hotbar under the food on your left wrist (off = hotbar hidden; cycle with the right stick).");
            WristMinimap = Config.Bind("UI", "WristMinimap", true, "A round minimap on your right-wrist watch, left of the forsaken power (off = no small minimap at all; the full map still opens).");
            WristMinimapSize = Config.Bind("UI", "WristMinimapSize", 0.08f, "Diameter of the wrist minimap (metres).");
            WristMinimapZoomOut = Config.Bind("UI", "WristMinimapZoomOut", 3f, "Touching the wrist minimap with your left hand zooms it out by this factor; touching it again zooms back in.");
            WristMinimapOffset = Config.Bind("UI", "WristMinimapOffset", new Vector3(-0.085f, -0.02f, 0f),
                "Centre of the wrist minimap relative to the forsaken power button (metres): x = right, y = up, z = into your arm.");
            WristAmmo = Config.Bind("UI", "WristAmmo", true, "Left watch: icon and count of the arrows/bolts you have selected.");
            WristHudRound = Config.Bind("UI", "WristHudRound", true,
                "Left watch: health and stamina as two arcs that form a circle, eitr as a thinner ring inside it. Off = straight bars. Restart the game after changing this.");
            InteractLaser = Config.Bind("Input", "InteractLaser", true,
                "Point your right hand at chests, workbenches, beds, doors, items... to select them (beam + floating hover text), then press right B. Off = look at them instead.");
            InteractWhileBuilding = Config.Bind("Input", "InteractWhileBuilding", true,
                "Open doors, chests, workbenches etc. with Use (right B) while the hammer/hoe/cultivator is out (vanilla doesn't allow it).");
            OfferFromInventory = Config.Bind("Input", "OfferFromInventory", true,
                "Pressing Use on a boss altar (or an altar item stand) offers the required item from your inventory.");
            VRCinema = Config.Bind("UI", "CinemaScreen", true, "Show cutscenes (e.g. the dream after sleeping) on a big screen in a dark room. Press A to skip.");
            CinemaWidth = Config.Bind("UI", "CinemaWidth", 4.6f, "Width of the cutscene screen (metres).");
            CinemaDistance = Config.Bind("UI", "CinemaDistance", 3.5f, "Distance of the cutscene screen (metres).");
            MenuWindowGap = Config.Bind("UI", "MenuWindowGap", 0.02f,
                "Main menu world list: gap between the window's right edge and the middle of the view (campfire), as a fraction of the menu width.");
            MinimapOnlyWhenLooking = Config.Bind("UI", "MinimapOnlyWhenLooking", true, "The wrist minimap is only shown while you look at your right wrist.");
            AutoEquipShield = Config.Bind("Combat", "AutoEquipShield", true,
                "Equipping a one-handed weapon also equips the first shield in your hotbar (when your left hand is empty).");
            ShipHudInView = Config.Bind("UI", "ShipHudInView", true, "While sailing, the wind and rudder indicator sits on the ship's mast at eye height, turned towards you.");
            ShipHudDistance = Config.Bind("UI", "ShipHudDistance", 0.25f, "How far (metres) the mast wind/rudder display sits out from the mast towards you.");
            ShipHudHeight = Config.Bind("UI", "ShipHudHeight", -0.10f, "Height (metres) of the centre of the mast wind/rudder display relative to your eyes (negative = below eye level).");
            ShipHudSizeDistance = Config.Bind("UI", "ShipHudSizeDistance", 3.0f, "When you stand farther than this (metres) from the mast display, it grows so it looks as big as from this distance (bigger ships, e.g. the longship). 0 = fixed size.");
            ShipRudderScale = Config.Bind("UI", "ShipRudderScale", 1.6f, "Size of the rudder/steering indicator on the mast, relative to the game's own size.");
            ShipRudderRaise = Config.Bind("UI", "ShipRudderRaise", 60f, "Moves the rudder indicator up towards the wind indicator (HUD pixels; negative moves it down).");
            WristPowerButton = Config.Bind("UI", "WristPowerButton", true,
                "Elder (Forsaken) power on top of your right wrist, like a watch: touch it with your left controller to activate it.");
            WristQuickUse = Config.Bind("UI", "WristQuickUse", true,
                "Food and potion buttons next to the power button on your right forearm (next edible food / first potion in your inventory). Touch with your left index finger.");
            WristBarNotches = Config.Bind("UI", "WristBarNotches", true, "Notches on the wrist bars every 25 points (thicker every 100).");
            WristBarNumbers = Config.Bind("UI", "WristBarNumbers", true, "Current / maximum values inside the wrist bars.");
            ShipTurnsView = Config.Bind("Comfort", "ShipTurnsView", true,
                "On a ship, your view turns with the ship so the deck stays still around you. Off = your view keeps its direction and the ship swings under you.");
            HideBody = Config.Bind("Body", "HideBody", true,
                "Half-Life: Alyx style: hide your whole character (body, hands, clothes, armour). Only held weapons/tools/shields stay visible and follow your controllers. " +
                "Off = show the body with the options below (HideTorso, HideChestArmor, HideHead).");
            BodyShadow = Config.Bind("Body", "BodyShadow", false, "With HideBody: keep your character's shadow on the ground.");
            ShowFeet = Config.Bind("Body", "ShowFeet", false, "With HideBody: still show your lower legs and feet (with leg armour and boots), so you can see where you stand.");
            HideTorso = Config.Bind("Body", "HideTorso", true, "Don't draw your character's torso (chest, belly, neck, shoulders). Arms, hands and legs stay.");
            ShowAttackAnimations = Config.Bind("Body", "ShowAttackAnimations", true, "Trigger attacks play the game's swing animation (arms leave the controllers briefly).");
            BowRotationOffset = Config.Bind("Body", "BowRotationOffset", Vector3.zero, "Extra rotation of the left hand while holding a bow (Euler degrees), on top of IKHandRotationOffset.");
            GrappleModelRotation = Config.Bind("Body", "GrappleModelRotation", new Vector3(0f, 0f, 0f), "Rotation of the grappling hook model relative to the right controller (Euler degrees). z rolls it around the barrel (180 = upside down).");
            FlipSpears = Config.Bind("Body", "FlipSpears", true, "Hold spears point-up (Valheim holds them point-down for its overhand stab).");
            SpearThrowGrip = Config.Bind("Combat", "SpearThrowGrip", true, "With a spear: rest your right thumb on the trackpad for a throw grip (point forward along your right hand's aim, reticle shown, right trigger throws); lift it for the normal grip (right trigger stabs).");
            AimReticle = Config.Bind("Combat", "AimReticle", true, "Show a reticle in the world where your bow / ranged weapon points.");
            AimReticleOpacity = Config.Bind("Combat", "AimReticleOpacity", 0.25f, new ConfigDescription("How opaque the aim reticle is (0 = invisible, 1 = solid). It gets a little stronger at full draw.", new AcceptableValueRange<float>(0f, 1f)));
            AutoCrouch = Config.Bind("Comfort", "AutoCrouch", true, "Crouch (sneak) in game when you physically duck. Turn off for seated play.");
            AutoCrouchRatio = Config.Bind("Comfort", "AutoCrouchRatio", 0.8f, "Crouch when your head is below this fraction of your standing height.");
            PhysicalBow = Config.Bind("Combat", "PhysicalBow", true, "Bow in the left hand: grab the string with the right grip near the bow, pull back, release to shoot.");
            BowDrawLength = Config.Bind("Combat", "BowDrawLength", 0.55f, "Hand distance (metres) for a full draw.");
            HandBuilding = Config.Bind("Building", "HandBuilding", true, "With a hammer/hoe/cultivator, aim piece placement with your right hand (laser) instead of your head.");
            WristHud = Config.Bind("UI", "WristHud", true, "Health, stamina and eitr bars on the inside of your left wrist.");
            WristHudWatch = Config.Bind("UI", "WristHudWatch", true,
                "Left-wrist HUD on the back of the wrist like a watch: read it palm down, forearm across your chest. Off = old spot on the thumb side further up the forearm.");
            Vignette = Config.Bind("Comfort", "Vignette", 0.6f, "Darken the edges of your view while moving with the stick or smooth turning (0 = off, 1 = strong).");
            ShieldRaiseBlocks = Config.Bind("Combat", "ShieldRaiseBlocks", true, "With a shield equipped, raising your left hand in front of you blocks.");
            PhysicalHits = Config.Bind("Combat", "PhysicalHits", true,
                "Melee hits land where your weapon (or fist) physically touches. Uses the game's own damage, stamina and skill logic.");
            PhysicalHitSpeed = Config.Bind("Combat", "PhysicalHitSpeed", 2.0f, "Minimum weapon tip speed (m/s) for a physical hit.");
            PhysicalHitCooldown = Config.Bind("Combat", "PhysicalHitCooldown", 0.8f, "Minimum seconds between physical hits. Each hit also needs a new swing: the weapon has to come away from what it hit first.");

            MenuWeapons = Config.Bind("Main menu", "TryWeapons", false,
                "Show weapons on the right controller in the main menu (Fejd), to try grips. Flick the right stick up/down to cycle.");
            MenuWeaponList = Config.Bind("Main menu", "WeaponList",
                "CrossbowArbalest, StaffFireball, StaffIceShards, StaffThunderBlood, StaffGreenRoots, StaffSkeleton, StaffShield, StaffClusterbomb",
                "Item prefab names to cycle through, comma separated (same names as in the item database).");
            MenuWeaponPosition = Config.Bind("Main menu", "WeaponPosition", new Vector3(0f, 0f, 0f),
                "Position offset applied to every menu weapon, in controller space (metres). Hot-reloaded when the config file changes.");
            MenuWeaponRotation = Config.Bind("Main menu", "WeaponRotation", new Vector3(0f, 0f, 0f),
                "Rotation offset applied to every menu weapon, in degrees. Hot-reloaded when the config file changes.");
            MenuWeaponFire = Config.Bind("Main menu", "TryWeaponFire", false,
                "Fire the selected menu weapon with the trigger (cosmetic projectiles only - flight is not fully working in the menu; pointing at the menu panel, the trigger clicks the menu instead).");
            MenuWeaponSpeed = Config.Bind("Main menu", "ProjectileSpeed", 35f,
                "Speed of fired menu projectiles (metres per second).");

            ShowHands = Config.Bind("Hands", "ShowHands", false, "Show simple hand models at the controllers in menus (in game, the character's own hands are used when  is on).");
            HandPositionOffset = Config.Bind("Hands", "PositionOffset", new Vector3(0f, -0.03f, -0.1f), "Hand model offset from the controller tip, in controller space (metres).");
            HandRotationOffset = Config.Bind("Hands", "RotationOffset", Vector3.zero, "Extra hand model rotation (Euler degrees).");

            // v0.1 defaulted ForceGamepadMode to true; the laser pointer needs it off, so reset it once.
            var cfgVersion = Config.Bind("Internal", "ConfigVersion", 1, "Used for config migrations. Don't edit.");
            if (cfgVersion.Value < 2) { ForceGamepadMode.Value = false; cfgVersion.Value = 2; }
            // v0.3: physical hits replace the animated swing-to-attack.
            if (cfgVersion.Value < 3) { SwingToAttack.Value = false; cfgVersion.Value = 3; }
            // v0.5: the v0.4 hand tilt default was backwards (weapons leaned back).
            if (cfgVersion.Value < 4)
            {
                if (IKHandRotationOffset.Value == new Vector3(-30f, 0f, 0f)) IKHandRotationOffset.Value = new Vector3(35f, 0f, 0f);
                cfgVersion.Value = 4;
            }
            if (cfgVersion.Value < 5)
            {
                // v0.6.2: no hotbar on the wrist, no simple hands in menus (user preference).
                WristHotbar.Value = false; ShowHands.Value = false; cfgVersion.Value = 5;
            }
            if (cfgVersion.Value < 6)
            {
                // v0.7.3: show distant trees/rocks/buildings further out (less pop-in).
                if (Mathf.Approximately(LodBias.Value, 1f)) LodBias.Value = 1.75f;
                cfgVersion.Value = 6;
            }
            if (cfgVersion.Value < 7)
            {
                // v0.7.4: minimap removed from the right arm (user preference).
                WristMinimap.Value = false;
                cfgVersion.Value = 7;
            }

            if (cfgVersion.Value < 8)
            {
                // v0.8.0: physical hits landed too often (0.45 s); one hit per swing, at most every 0.8 s.
                if (Mathf.Approximately(PhysicalHitCooldown.Value, 0.45f)) PhysicalHitCooldown.Value = 0.8f;
                cfgVersion.Value = 8;
            }
            if (cfgVersion.Value < 9)
            {
                // v0.8.1: cutscene screen 15% bigger (user preference).
                if (Mathf.Approximately(CinemaWidth.Value, 4f)) CinemaWidth.Value = 4.6f;
                cfgVersion.Value = 9;
            }

            if (cfgVersion.Value < 10)
            {
                // v0.9.1: quieter log.
                PerfLog.Value = false;
                cfgVersion.Value = 10;
            }

            if (cfgVersion.Value < 11)
            {
                // v0.9.3: the minimap is back, now round and part of the right watch (user preference).
                WristMinimap.Value = true;
                cfgVersion.Value = 11;
            }

            if (!Enabled.Value) { Logger.LogInfo("Disabled in config."); return; }

            // No headset / SteamVR? Stay out of the way and let the game run flat.
            try
            {
                if (!OpenVR.IsRuntimeInstalled() || !OpenVR.IsHmdPresent())
                {
                    Logger.LogWarning("SteamVR runtime or HMD not found. ValheimVR disabled, starting flat.");
                    return;
                }
                // Only go VR if SteamVR is already running. A Background-type init never launches SteamVR:
                // it fails with Init_NoServerForBackgroundApp when no server is up.
                var probeErr = EVRInitError.None;
                OpenVR.InitInternal(ref probeErr, EVRApplicationType.VRApplication_Background);
                if (probeErr == EVRInitError.None) OpenVR.ShutdownInternal();
                if (probeErr != EVRInitError.None)
                {
                    Logger.LogWarning("SteamVR is not running (" + probeErr + "). ValheimVR disabled, starting flat. Start SteamVR before the game to play in VR.");
                    return;
                }
            }
            catch (DllNotFoundException)
            {
                Logger.LogError("OpenVR native library not found or failed to load. Linux: libopenvr_api.so (linux64) in valheim_Data/Plugins. Windows: 64-bit openvr_api.dll next to valheim.exe. Starting flat.");
                return;
            }

            var go = new GameObject("ValheimVR");
            DontDestroyOnLoad(go);
            go.AddComponent<VRManager>();
            go.AddComponent<VRUI>();

            // Patch class-by-class so one wrong method name doesn't take down every other patch.
            var harmony = new Harmony(Guid);
            int patched = 0;
            foreach (var t in typeof(Plugin).Assembly.GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); patched++; }
                catch (Exception e) { Logger.LogError("Patch " + t.Name + " FAILED: " + e.Message); }
            }
            Logger.LogInfo("ValheimVR " + Version + ": " + patched + " patches applied.");
        }
    }
}

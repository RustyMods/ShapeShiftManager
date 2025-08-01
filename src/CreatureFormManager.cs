using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using JetBrains.Annotations;
using UnityEngine;
using static UnityEngine.Object;
using Random = UnityEngine.Random;

namespace ShapeShiftManager;

public class CreatureFormManager
{
    private static GameObject m_root = null!;
    
    private struct BundleId
    {
        [UsedImplicitly] public string assetBundleFileName;
        [UsedImplicitly] public string folderName;
    }
    
    private static readonly Dictionary<BundleId, AssetBundle> bundleCache = new();

    private static AssetBundle RegisterAssetBundle(string assetBundleFileName, string folderName = "assets")
    {
        BundleId id = new() { assetBundleFileName = assetBundleFileName, folderName = folderName };
        if (!bundleCache.TryGetValue(id, out AssetBundle assets))
        {
            assets = bundleCache[id] = Resources.FindObjectsOfTypeAll<AssetBundle>().FirstOrDefault(a => a.name == assetBundleFileName) ?? AssetBundle.LoadFromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream(Assembly.GetExecutingAssembly().GetName().Name + $".{folderName}." + assetBundleFileName));
        }

        return assets;
    }

    private static ZNetScene m_scene = null!;
    private static GameObject m_playerPrefab = null!;

    private static readonly Dictionary<string, CreatureForm> m_registry = new();
    public static readonly Dictionary<string, CreatureForm> m_sourceToCreatures = new();
    private static readonly Dictionary<string, CreatureForm> m_creatures = new();
    public static readonly Dictionary<string, CreatureForm> m_itemToCreatures = new();
    private static readonly List<GameObject> m_prefabsToRegister = new();

    public static string m_currentModel = "";
    private static float m_defaultCameraMaxDistance;
    public static string m_currentCreature = "";

    public CreatureFormManager(GameObject root)
    {
        m_root = root;
        Harmony harmony = new("org.bepinex.helpers.CreatureFormManager");
        harmony.Patch(AccessTools.DeclaredMethod(typeof(FejdStartup), nameof(FejdStartup.Awake)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_FejdStartup))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Localization), nameof(Localization.LoadCSV)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(LocalizeKey),
                nameof(LocalizeKey.AddLocalizedKeys))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Application), "CallLogCallback"),
            prefix: new HarmonyMethod(
                AccessTools.DeclaredMethod(typeof(CreatureFormManager), nameof(Patch_Application))));
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(BaseAI), nameof(BaseAI.IsEnemy),
                new[] { typeof(Character), typeof(Character) }),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_BaseAI_IsEnemy))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ObjectDB), nameof(ObjectDB.Awake)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_ObjectDB))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.SyncVelocity)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Character_SyncVelocity))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Humanoid), nameof(Humanoid.StartAttack)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Humanoid_StartAttack))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.SetControls)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_SetControls))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.UpdateDodge)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_UpdateDodge))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.Awake)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Character_Awake))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.UpdateFlying)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Character_UpdateFlying))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.OnSwimming)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_OnSwimming))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.UpdateStats), new []{typeof(float)}),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_UpdateStats))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.SetSkinColor)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_SetSkinColor))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.SetHairColor)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_SetHairColor))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.SetPlayerModel)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_SetPlayerModel))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.SetupVisEquipment)),
            prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_SetupVisEquipment))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(VisEquipment), nameof(VisEquipment.AttachArmor)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_VisEquipment_AttachArmor))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(VisEquipment), nameof(VisEquipment.AttachItem)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_VisEquipment_AttachItem))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Humanoid), nameof(Humanoid.UnequipItem)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Humanoid_UnEquipItem))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Humanoid), nameof(Humanoid.EquipItem)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Humanoid_EquipItem))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(GameCamera), nameof(GameCamera.GetCameraPosition)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_GameCamera_GetCameraPosition))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(GameCamera), nameof(GameCamera.Awake)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_GameCamera_Awake))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Player), nameof(Player.ConsumeItem)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Player_ConsumeItem))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.GetLookYaw)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Character_GetLookYaw))));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Attack), nameof(Attack.GetMeleeAttackDir)),
            postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CreatureFormManager),
                nameof(Patch_Attack_GetMeleeAttackDir))));
    }

    [Description("Trigger transformation on a player, set duration of effect")]
    public static bool TriggerTransformation(Player player, string creature, float duration)
    {
        if (player == null) return false;
        if (GetCreature(creature) is not { } data) return false;
        if (player.GetSEMan().AddStatusEffect(data.StatusEffect) is not { } effect) return false;
        effect.m_ttl = duration;
        return true;
    }

    public static void Revert(Player player)
    {
        var effects = new List<StatusEffect>(player.GetSEMan().GetStatusEffects().Where(x => x is SE_Shapeshift));
        foreach (var effect in effects) player.GetSEMan().RemoveStatusEffect(effect);
    }

    public static CreatureForm? GetRegisteredCreature(string sourcePrefab) =>
        m_registry.TryGetValue(sourcePrefab, out CreatureForm result) ? result : null;

    [Description("Returns all registered creature forms")]
    public static List<CreatureForm> GetAllRegisteredCreatures() => m_registry.Values.ToList();
    
    [Description("Returns all created creature forms")]
    public static Dictionary<string, CreatureForm> GetAllCreatureForms() => m_creatures;

    [Description("Returns true if instance is creature form, example: IsCreature(Player.m_localPlayer.name)")]
    public static bool IsCreatureForm(string prefabName) =>
        m_creatures.ContainsKey(prefabName.Replace("(Clone)", string.Empty));

    [Description("Returns data of the creature form, example: TryGetCreature(Player.m_localPlayer.name)")]
    public static bool TryGetCreature(string prefabName, out CreatureForm creatureForm) =>
        m_creatures.TryGetValue(prefabName.Replace("(Clone)", string.Empty), out creatureForm);

    [Description("Returns true if creature can be shapeshifted into, example: IsValidPrefabName('Boar')")]
    public static bool IsValidPrefabName(string prefabName) => m_sourceToCreatures.ContainsKey(prefabName);

    [Description("Returns creature data, example: GetCreature('Boar')")]
    public static CreatureForm? GetCreature(string prefab)
    {
        return !m_sourceToCreatures.TryGetValue(prefab, out CreatureForm data) ? null : data;
    }

    [Description("Returns source prefab to creature dictionary")]
    public static Dictionary<string, CreatureForm> GetSourceToCreatureFormDict() => m_sourceToCreatures;

    #region Patches

    private static void Patch_Application(string logString, string stackTrace, LogType type, ref bool __runOriginal)
    {
        if (type == LogType.Warning && logString.Contains("Invalid Layer Index '1'"))
        {
            // Prevent Unity from printing this specific warning
            __runOriginal = false;
        }
    }

    private static void Patch_BaseAI_IsEnemy(Character a, Character b, ref bool __result)
    {
        if (!__result) return;
        if (b != Player.m_localPlayer && a != Player.m_localPlayer) return;
        if (TryGetCreature(a.name, out CreatureForm data))
        {
            if (data.Group.IsNullOrWhiteSpace()) return;
            if (String.Equals(b.m_faction.ToString(), data.Group, StringComparison.CurrentCultureIgnoreCase))
            {
                __result = false;
            }
        }
        else if (TryGetCreature(b.name, out data))
        {
            if (data.Group.IsNullOrWhiteSpace()) return;
            if (String.Equals(b.m_faction.ToString(), data.Group, StringComparison.CurrentCultureIgnoreCase))
            {
                __result = false;
            }
        }
    }

    private static bool m_loaded;

    private static void Patch_FejdStartup(FejdStartup __instance)
    {
        if (m_loaded) return;
        Dictionary<string, string> localizeKeys = new()
        {
            { "label_shapeshift", "Wyrdform" },
            { "label_shapeshift_desc", "Take the form of" },
            { "msg_shapeshift", "Shapeshifting to" },
            { "label_duration", "Duration" },
            { "label_disabled", "DISABLED" },
            { "msg_require_melee", "Missing melee weapon" },
            { "msg_require_ranged", "Missing ranged weapon" },
            { "label_saddle", "Saddle" },
            { "label_friendly", "Allied with" },
            { "label_wolves", "wolves" },
            { "label_boars", "boars" },
            { "label_loxen", "loxen" },
            { "label_chickens", "chickens" },
            { "label_asksvins", "asksvins" },
            { "label_mist_vision", "Mist Vision" }
        };
        foreach (var kvp in localizeKeys)
        {
            var local = new LocalizeKey(kvp.Key);
            local.English(kvp.Value);
        }
        m_scene = __instance.m_objectDBPrefab.GetComponent<ZNetScene>();
        m_playerPrefab = __instance.m_playerPrefab;
        foreach (var creature in m_registry.Values) creature.Setup();
        m_loaded = true;
    }

    private static void Patch_ObjectDB()
    {
        if (!ZNetScene.instance) return;
        foreach (var creature in m_creatures.Values)
        {
            RegisterToScene(creature.Prefab);
            if (creature.ConsumeItem is {} item) RegisterToDB(item.gameObject);
            RegisterStatusEffect(creature.StatusEffect);
        }

        foreach (var prefab in m_prefabsToRegister)
        {
            RegisterToScene(prefab);
        }
    }

    private static bool Patch_Character_SyncVelocity(Character __instance)
    {
        if (__instance == null) return false;
        if (__instance.m_nview == null) return false;
        if (__instance.m_nview.GetZDO() == null) return false;
        if (!__instance.m_nview.GetZDO().IsValid()) return false;
        if (__instance.m_body == null) return false;
        return true;
    }

    private static bool Patch_Humanoid_StartAttack(Humanoid __instance, bool secondaryAttack, ref bool __result)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return true;
        if (data.UsePlayerAnimator) return true;
        __result = data.OnStartAttack?.Invoke(data, __instance, secondaryAttack) ?? false;
        return false;
    }

    private static void Patch_Player_SetControls(Player __instance, bool block, bool jump)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        if (data.UsePlayerAnimator) return;
        if (__instance.InAttack() && !__instance.HaveQueuedChain() || __instance.InDodge() ||
            !__instance.CanMove() || __instance.IsKnockedBack() || __instance.IsStaggering() ||
            __instance.InMinorAction())
        {
            return;
        }

        data.OnSetControls?.Invoke(data, __instance, block, jump);
    }

    private static bool Patch_Player_UpdateDodge(Player __instance, float dt)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return true;
        if (data.UsePlayerAnimator) return true;
        __instance.m_queuedDodgeTimer -= dt;
        if (__instance.m_queuedDodgeTimer > 0.0 && __instance.IsOnGround() && !__instance.IsDead() &&
            !__instance.InAttack() && !__instance.IsEncumbered() && !__instance.InDodge() &&
            !__instance.IsStaggering())
        {
            float staminaUse = __instance.m_dodgeStaminaUsage -
                               __instance.m_dodgeStaminaUsage * __instance.GetEquipmentMovementModifier() +
                               __instance.m_dodgeStaminaUsage * __instance.GetEquipmentDodgeStaminaModifier();
            __instance.m_seman.ModifyDodgeStaminaUsage(staminaUse, ref staminaUse);

            if (__instance.HaveStamina(staminaUse))
            {
                __instance.ClearActionQueue();
                __instance.m_queuedDodgeTimer = 0.0f;
                __instance.m_dodgeInvincible = true;
                data.OnDodge?.Invoke(data, __instance);
                __instance.AddNoise(5f);
                __instance.UseStamina(staminaUse);
                var transform = __instance.transform;
                __instance.m_dodgeEffects.Create(transform.position, Quaternion.identity, transform);
                __instance.m_inDodge = true;
            }
            else
            {
                Hud.instance.StaminaBarEmptyFlash();
                __instance.m_inDodge = false;
            }
        }
        else
        {
            __instance.m_inDodge = false;
        }

        __instance.m_dodgeInvincibleCached = false;
        return false;
    }

    private static void Patch_Character_Awake(Character __instance)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        if (data.HeadTransform.IsNullOrWhiteSpace() || data.HeadTransform == "Head") return;
        __instance.m_head = Utils.FindChild(__instance.transform, data.HeadTransform);
    }

    private static void Patch_Character_GetLookYaw(Character __instance, ref Quaternion __result)
    {
        if (__instance is not Player) return;
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        if (!data.InvertLookYaw) return;
        Quaternion oppositeYaw = __instance.m_lookYaw * Quaternion.Euler(0f, 180f, 0f);
        __result = oppositeYaw;
    }

    private static void Patch_Attack_GetMeleeAttackDir(Attack __instance, ref Vector3 attackDir)
    {
        if (__instance.m_character is not Player player) return;
        if (!TryGetCreature(player.name, out CreatureForm data)) return;
        if (!data.InvertLookYaw) return;
        attackDir = Vector3.Reflect(attackDir, Vector3.up);
    }

    private static bool Patch_Character_UpdateFlying(Character __instance, float dt)
    {
        if (__instance is not Player player) return true;
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return true;
        if (!data.CanFly || !__instance.IsFlying()) return true;

        if (__instance.m_run)
        {
            float num1 = player.m_runStaminaDrain *
                         Mathf.Lerp(1f, 0.5f, player.m_skills.GetSkillFactor(Skills.SkillType.Run));
            float num2 = num1 - num1 * player.GetEquipmentMovementModifier();
            float drain = num2 + num2 * player.GetEquipmentRunStaminaModifier();
            __instance.UseStamina(dt * drain * Game.m_moveStaminaRate);
        }

        Character.takeInputDelay = Mathf.Max(0, 0f, Character.takeInputDelay - dt);
        float num = (__instance.m_run ? __instance.m_flyFastSpeed : __instance.m_flySlowSpeed) *
                    __instance.GetAttackSpeedFactorMovement();

        Vector3 dir = __instance.m_moveDir * num;

        bool isMoving = __instance.m_moveDir.magnitude > 0f;
        // Only apply pitch-based vertical movement when the player is actually moving horizontally
        if (player.HaveStamina(1f) && isMoving)
        {
            float upwardSpeed = num * Mathf.Sin(-player.m_lookPitch * Mathf.Deg2Rad);
            dir.y = upwardSpeed;
        }
        else if (!player.HaveStamina(1f))
        {
            // Only apply downward movement when out of stamina
            --dir.y;
        }

        Transform transform = player.transform;

        player.m_currentVel = Vector3.Lerp(player.m_currentVel, dir, data.FlyAcceleration);
        player.m_body.velocity = player.m_currentVel;
        player.m_body.useGravity = false;
        player.m_lastGroundTouch = 0.0f;
        player.m_maxAirAltitude = transform.position.y;
        if (isMoving)
        {
            if (data.InvertLookYaw)
            {
                Quaternion oppositeYaw = player.m_lookYaw * Quaternion.Euler(0f, 180f, 0f);
                player.m_body.rotation = Quaternion.RotateTowards(transform.rotation, oppositeYaw, 100f * dt);
            }
            else
            {
                player.m_body.rotation = Quaternion.RotateTowards(transform.rotation, player.m_lookYaw, 100f * dt);
            }
        }

        player.m_body.angularVelocity = Vector3.zero;
        player.UpdateEyeRotation();

        float num5 = Vector3.Dot(__instance.m_currentVel, __instance.transform.forward);
        float num3 = Vector3.Dot(__instance.m_currentVel, __instance.transform.right);
        __instance.m_zanim.SetFloat(Character.s_forwardSpeed, num5);
        __instance.m_zanim.SetFloat(Character.s_sidewaySpeed, num3);
        __instance.m_zanim.SetFloat(Character.s_turnSpeed, __instance.m_currentTurnVel);
        __instance.m_zanim.SetBool(Character.s_inWater, false);
        __instance.m_zanim.SetBool(Character.s_onGround, false);
        __instance.m_zanim.SetBool(Character.s_encumbered, false);
        __instance.m_zanim.SetBool(Character.s_flying, true);

        return false;
    }

    private static bool Patch_Player_OnSwimming(Player __instance, Vector3 targetVel, float dt)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return true;
        if (!data.WaterCreature) return true;
        if (targetVel.magnitude > 0.10000000149011612)
        {
            var num = Mathf.Lerp(__instance.m_swimStaminaDrainMinSkill, __instance.m_swimStaminaDrainMaxSkill,
                __instance.m_skills.GetSkillFactor(Skills.SkillType.Swim));
            var staminaUse = num + num * __instance.GetEquipmentSwimStaminaModifier();
            __instance.m_seman.ModifySwimStaminaUsage(staminaUse, ref staminaUse);
            __instance.UseStamina(dt * staminaUse * Game.m_moveStaminaRate);
            __instance.m_swimSkillImproveTimer += dt;
            if (__instance.m_swimSkillImproveTimer > 1.0)
            {
                __instance.m_swimSkillImproveTimer = 0.0f;
                __instance.RaiseSkill(Skills.SkillType.Swim);
            }
        }

        if (__instance.HaveStamina()) return false;
        __instance.m_drownDamageTimer += dt;
        if (__instance.m_drownDamageTimer <= 1.0) return false;
        __instance.m_drownDamageTimer = 0.0f;
        return false;
    }

    private static bool Patch_Player_UpdateStats(Player __instance, float dt)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return true;
        if (!data.WaterCreature) return true;
        if (__instance.InIntro() || __instance.IsTeleporting())
            return false;
        __instance.m_timeSinceDeath += dt;
        __instance.UpdateModifiers();
        __instance.UpdateFood(dt, false);
        var flag = __instance.IsEncumbered();
        var maxStamina = __instance.GetMaxStamina();
        var num1 = 1f;
        if (__instance.IsBlocking()) num1 *= 0.8f;
        if (((__instance.InAttack() || __instance.InDodge() ? 1 : __instance.m_wallRunning ? 1 : 0) | (flag ? 1 : 0)) !=
            0)
            num1 = 0.0f;
        var num2 = (__instance.m_staminaRegen + (float)(1.0 - __instance.m_stamina / (double)maxStamina) *
            __instance.m_staminaRegen * __instance.m_staminaRegenTimeMultiplier) * num1;
        var staminaMultiplier = 1f;
        __instance.m_seman.ModifyStaminaRegen(ref staminaMultiplier);
        var num3 = num2 * staminaMultiplier;
        __instance.m_staminaRegenTimer -= dt;
        if (__instance.m_stamina < (double)maxStamina && __instance.m_staminaRegenTimer <= 0.0)
            __instance.m_stamina =
                Mathf.Min(maxStamina, __instance.m_stamina + num3 * dt * Game.m_staminaRegenRate);
        __instance.m_nview.GetZDO().Set(ZDOVars.s_stamina, __instance.m_stamina);
        var maxEitr = __instance.GetMaxEitr();
        var num4 = 1f;
        if (__instance.IsBlocking())
            num4 *= 0.8f;
        if (__instance.InAttack() || __instance.InDodge())
            num4 = 0.0f;
        var num5 = (__instance.m_eiterRegen +
                    (float)(1.0 - __instance.m_eitr / (double)maxEitr) * __instance.m_eiterRegen) * num4;
        var eitrMultiplier = 1f;
        __instance.m_seman.ModifyEitrRegen(ref eitrMultiplier);
        var num6 = eitrMultiplier + __instance.GetEquipmentEitrRegenModifier();
        var num7 = num5 * num6;
        __instance.m_eitrRegenTimer -= dt;
        if (__instance.m_eitr < (double)maxEitr && __instance.m_eitrRegenTimer <= 0.0)
            __instance.m_eitr = Mathf.Min(maxEitr, __instance.m_eitr + num7 * dt);
        __instance.m_nview.GetZDO().Set(ZDOVars.s_eitr, __instance.m_eitr);
        if (flag)
        {
            if (__instance.m_moveDir.magnitude > 0.10000000149011612)
                __instance.UseStamina(__instance.m_encumberedStaminaDrain * dt);
            __instance.m_seman.AddStatusEffect(SEMan.s_statusEffectEncumbered);
            __instance.ShowTutorial("encumbered");
        }
        else
        {
            __instance.m_seman.RemoveStatusEffect(SEMan.s_statusEffectEncumbered);
        }

        if (!__instance.HardDeath())
            __instance.m_seman.AddStatusEffect(SEMan.s_statusEffectSoftDeath);
        else
            __instance.m_seman.RemoveStatusEffect(SEMan.s_statusEffectSoftDeath);
        __instance.UpdateEnvStatusEffects(dt);
        return false;
    }

    private static bool Patch_Player_SetSkinColor(Player __instance) => __instance.m_visEquipment != null;
    private static bool Patch_Player_SetHairColor(Player __instance) => __instance.m_visEquipment != null;
    private static bool Patch_Player_SetPlayerModel(Player __instance) => __instance.m_visEquipment != null;
    private static bool Patch_Player_SetupVisEquipment(Player __instance) => __instance.m_visEquipment != null;

    private static void Patch_VisEquipment_AttachArmor(VisEquipment __instance, int itemHash,
        ref List<GameObject> __result)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        if (data.HideArmor)
        {
            foreach (var instance in __result)
            {
                instance.SetActive(false);
            }
        }

        var itemPrefab = ObjectDB.instance.GetItemPrefab(itemHash);
        var component = itemPrefab.GetComponent<ItemDrop>();


        var result = data.OnAttachArmor?.Invoke(data, __instance, component.m_itemData.m_shared.m_itemType) ??
                     new List<GameObject>();
        if (result.Count > 0)
        {
            foreach (var instance in __result)
            {
                Destroy(instance);
            }

            __result = result;
        }
    }

    private static void Patch_VisEquipment_AttachItem(VisEquipment __instance, int itemHash, ref GameObject __result)
    {
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        var itemPrefab = ObjectDB.instance.GetItemPrefab(itemHash);
        var component = itemPrefab.GetComponent<ItemDrop>();
        bool helmet = component.m_itemData.m_shared.m_itemType is ItemDrop.ItemData.ItemType.Helmet;
        if (helmet)
        {
            if (data.HideHelmet) __result.SetActive(false);
        }
        else
        {
            if (data.HideWeapons) __result.SetActive(false);
        }

        GameObject? result = data.OnAttachItem?.Invoke(data, __instance, helmet);
        if (result != null)
        {
            Destroy(__result);
            __result = result;
        }
    }

    private static void Patch_Humanoid_UnEquipItem(Humanoid __instance, ItemDrop.ItemData? item)
    {
        if (item == null) return;
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        if (item.m_shared.m_itemType != data.LevelEffectTrigger) return;
        data.OnUnEquipItem?.Invoke(data, __instance, item);
    }

    private static void Patch_Humanoid_EquipItem(Humanoid __instance, ItemDrop.ItemData? item)
    {
        if (item == null) return;
        if (!TryGetCreature(__instance.name, out CreatureForm data)) return;
        if (item.m_shared.m_itemType != data.LevelEffectTrigger) return;
        data.OnEquipItem?.Invoke(data, __instance, item);
    }

    private static void Patch_GameCamera_GetCameraPosition(GameCamera __instance, float dt, ref Vector3 pos,
        ref Quaternion rot)
    {
        var player = Player.m_localPlayer;
        if (!player) return;
        if (!TryGetCreature(player.name, out CreatureForm data)) return;
        if (player == null) return;
        if (data.OnGetCameraPosition == null && data.OnGetCameraRotation == null) return;
        if (data.OnGetCameraPosition?.Invoke(__instance, player) is { } cameraPos)
        {
            float distance = __instance.m_distance;
            Vector3 backwards = -player.m_eye.transform.forward;
            if (__instance.m_smoothYTilt && !player.InIntro())
            {
                distance = Mathf.Lerp(distance, 1.5f, Utils.SmoothStep(0.0f, -0.5f, backwards.y));
            }

            Vector3 end = cameraPos + backwards * distance;
            pos = end;
        }

        if (data.OnGetCameraRotation?.Invoke(__instance, player) is { } cameraRot)
        {
            rot = cameraRot;
        }
    }

    private static void Patch_GameCamera_Awake(GameCamera __instance)
    {
        m_defaultCameraMaxDistance = __instance.m_maxDistance;
    }

    private static void Patch_Player_ConsumeItem(Player __instance, ref bool __result)
    {
        if (!__result) return;
        if (!IsCreatureForm(__instance.name)) return;
        __instance.m_animator.SetTrigger("consume");
    }
    
    #endregion

    private static void RegisterStatusEffect(StatusEffect status)
    {
        if (!ObjectDB.instance.m_StatusEffects.Contains(status)) ObjectDB.instance.m_StatusEffects.Add(status);
    }

    private static void RegisterToScene(GameObject? prefab)
    {
        if (prefab == null) return;
        if (!ZNetScene.instance.m_prefabs.Contains(prefab)) ZNetScene.instance.m_prefabs.Add(prefab);
        ZNetScene.instance.m_namedPrefabs[prefab.name.GetStableHashCode()] = prefab;
    }

    private static void RegisterToDB(GameObject? prefab)
    {
        if (prefab == null) return;
        if (!ObjectDB.instance.m_items.Contains(prefab)) ObjectDB.instance.m_items.Add(prefab);
        ObjectDB.instance.m_itemByHash[prefab.name.GetStableHashCode()] = prefab;
    }

    [PublicAPI]
    public class CreatureForm
    {
        [Description("Source prefab to clone from, if using custom creature")]
        private GameObject? SourceGameObject;
        private bool IsCustom;
        [Description("Source prefab name to clone from")]
        public readonly string SourcePrefabName;
        [Description("Prefab ID override, if empty, generated during creation as Shapeshift_prefabName")]
        public string OverrideName;
        [Description("Toggle to generate consume item to shapeshift")]
        public bool GenerateItem = false;
        [Description("Toggle to add consume status effect to item already in-game")]
        public bool EnableUseItem = false;
        [Description("Item to search for to add shapeshift status effect")]
        public string UseItem = "";
        [Description("Item to use to create consume item")]
        public string NewItem = "HealthUpgrade_GDKing";
        [Description("Scale to manipulate cloned item")]
        public float NewItemScale = 0.5f;
        [Description("Localized name, default uses original")]
        public string CreatureSharedName = "";
        [Description("Required during character awake")]
        public string HeadTransform = "Head";
        [Description("Created cloned creature to shapeshift into")]
        public GameObject Prefab = null!;
        [Description("Player component added to new creature")]
        public Player PlayerComponent = null!;
        [Description("Status effect generated to handle transformation, created during setup")]
        public SE_Shapeshift StatusEffect = null!;
        [Description("Prefab ID of new creature")]
        public string PrefabName = "";
        [Description("Items found on the humanoid component of the source prefab")]
        public readonly Dictionary<string, GameObject> AllItems = new();
        [Description("Toggle to replace animator")]
        public bool UsePlayerAnimator = false;
        [Description("Toggle to hide armor during VisEquipment AttachArmor")]
        public bool HideArmor = true;
        [Description("Toggle to hide helmet during VisEquipment AttachItem")]
        public bool HideHelmet = true;
        [Description("Toggle to hide weapons during VisEquipment AttachItem")]
        public bool HideWeapons = true;
        [Description("Toggle to enable flying override")]
        public bool CanFly = false;
        [Description("Toggle to require melee weapon")]
        public bool RequireWeapon = false;
        [Description("Toggle to require ranged weapon")]
        public bool RequireRanged = false;
        [Description("Set duration of status effect")]
        public float Duration = 500f;
        [Description("Toggle to override drowning in water and stamina regeneration while swimming")]
        public bool WaterCreature = false;
        [Description("Set fly acceleration")]
        public float FlyAcceleration = 1f;
        [Description("Toggle to invert look yaw during flight")]
        public bool InvertLookYaw = false;
        [Description("Set camera max distance")]
        public float CameraMaxDistance = 8f;
        [Description("Set faction override, main component stays as Players but BaseAI.IsEnemy is patched to allow for added faction")]
        public string Group = "";
        [Description("Toggle to allow not to lose skill experience on death")]
        public bool NoSkillDrain = false;
        [Description("Set item type to trigger OnEquip and OnUnequip patches")]
        public ItemDrop.ItemData.ItemType LevelEffectTrigger = ItemDrop.ItemData.ItemType.Helmet;
        [Description("Add behavior on spawn")]
        public Action<CreatureForm, GameObject>? OnSpawn;
        [Description("Add behavior on setup finish, best to use to modify data to make sure everything is loaded")]
        public Action<CreatureForm>? OnSetupFinish = null;
        [Description("Add behavior to override Humanoid.StartAttack")]
        public Func<CreatureForm, Humanoid, bool, bool>? OnStartAttack;
        [Description("Add behavior to override Player.SetControls")]
        public Action<CreatureForm, Player, bool, bool>? OnSetControls;
        [Description("Add behavior to override Player.OnDodge")]
        public Action<CreatureForm, Player>? OnDodge;
        [Description("Add behavior to override VisEquipment.AttachArmor")]
        public Func<CreatureForm, VisEquipment, ItemDrop.ItemData.ItemType, List<GameObject>>? OnAttachArmor;
        [Description("Add behavior to override VisEquipment.AttachItem")]
        public Func<CreatureForm, VisEquipment, bool, GameObject?>? OnAttachItem;
        [Description("Add behavior to trigger after Humanoid.UnequipItem (LevelEffectTrigger to manage what kind of item)")]
        public Action<CreatureForm, Humanoid, ItemDrop.ItemData>? OnUnEquipItem;
        [Description("Add behavior to trigger after Humanoid.EquipItem (LevelEffectTrigger to manage what kind of item)")]
        public Action<CreatureForm, Humanoid, ItemDrop.ItemData>? OnEquipItem;
        [Description("Add behavior to override GameCamerea.GetCameraPosition")]
        public Func<GameCamera, Player, Vector3>? OnGetCameraPosition;
        [Description("Add behavior to override GameCamera.GetCameraRotation")]
        public Func<GameCamera, Player, Quaternion>? OnGetCameraRotation;
        [Description("Add behavior after status effect created")]
        public Action<CreatureForm>? OnCreateStatusEffect;
        [Description("If generated item is true, saved here")]
        public ItemDrop? ConsumeItem;
        [Description("Internal variable to save current attack index to use for OnStartAttack or OnSetControls behaviors")]
        public int AttackIndex;

        [Description("Register in-game creature to transform into")]
        public CreatureForm(string prefabName, string Name = "")
        {
            SourcePrefabName = prefabName;
            OverrideName = Name;
            m_registry[OverrideName.IsNullOrWhiteSpace() ? SourcePrefabName : OverrideName] = this;
        }

        [Description("Register custom creature to transform into")]
        public CreatureForm(GameObject source, string Name = "")
        {
            SourcePrefabName = source.name;
            OverrideName = Name;
            SourceGameObject = source;
            m_registry[SourcePrefabName] = this;
            IsCustom = true;
        }

        [Description("Register custom creature to transform into")]
        public CreatureForm(string assetBundle, string prefabName, bool fromAssetBundle, string Name = "") : this(
            RegisterAssetBundle(assetBundle).LoadAsset<GameObject>(prefabName), Name){}

        private static GameObject? FindPrefab(string name) => m_scene.m_prefabs.Find(x => x.name == name);

        private void AddItems(GameObject[]? items)
        {
            if (items == null) return;
            foreach (var item in items)
            {
                if (item == null) continue;
                AllItems[item.name] = item;
            }
        }

        private void CopyPlayerValues()
        {
            var SourcePlayer = m_playerPrefab.GetComponent<Player>();
            PlayerComponent.m_maxPlaceDistance = SourcePlayer.m_maxPlaceDistance;
            PlayerComponent.m_maxInteractDistance = SourcePlayer.m_maxInteractDistance;
            PlayerComponent.m_scrollSens = SourcePlayer.m_scrollSens;
            PlayerComponent.m_staminaRegen = SourcePlayer.m_staminaRegen;
            PlayerComponent.m_runStaminaDrain = SourcePlayer.m_runStaminaDrain;
            PlayerComponent.m_sneakStaminaDrain = SourcePlayer.m_sneakStaminaDrain;
            PlayerComponent.m_swimStaminaDrainMinSkill = SourcePlayer.m_swimStaminaDrainMinSkill;
            PlayerComponent.m_swimStaminaDrainMaxSkill = SourcePlayer.m_swimStaminaDrainMaxSkill;
            PlayerComponent.m_dodgeStaminaUsage = SourcePlayer.m_dodgeStaminaUsage;
            PlayerComponent.m_weightStaminaFactor = SourcePlayer.m_weightStaminaFactor;
            PlayerComponent.m_eiterRegen = SourcePlayer.m_eiterRegen;
            PlayerComponent.m_eitrRegenDelay = SourcePlayer.m_eitrRegenDelay;
            PlayerComponent.m_autoPickupRange = SourcePlayer.m_autoPickupRange;
            PlayerComponent.m_maxCarryWeight = SourcePlayer.m_maxCarryWeight;
            PlayerComponent.m_hardDeathCooldown = SourcePlayer.m_hardDeathCooldown;
            PlayerComponent.m_baseCameraShake = SourcePlayer.m_baseCameraShake;
            PlayerComponent.m_placeDelay = SourcePlayer.m_placeDelay;
            PlayerComponent.m_removeDelay = SourcePlayer.m_removeDelay;
            PlayerComponent.m_drownEffects = SourcePlayer.m_drownEffects;
            PlayerComponent.m_spawnEffects = SourcePlayer.m_spawnEffects;
            PlayerComponent.m_removeEffects = SourcePlayer.m_removeEffects;
            PlayerComponent.m_dodgeEffects = SourcePlayer.m_dodgeEffects;
            PlayerComponent.m_autopickupEffects = SourcePlayer.m_autopickupEffects;
            PlayerComponent.m_skillLevelupEffects = SourcePlayer.m_skillLevelupEffects;
            PlayerComponent.m_equipStartEffects = SourcePlayer.m_equipStartEffects;
            PlayerComponent.m_placeMarker = SourcePlayer.m_placeMarker;
            PlayerComponent.m_tombstone = SourcePlayer.m_tombstone;
            PlayerComponent.m_valkyrie = SourcePlayer.m_valkyrie;
            PlayerComponent.m_textIcon = SourcePlayer.m_textIcon;
            PlayerComponent.m_baseHP = SourcePlayer.m_baseHP;
            PlayerComponent.m_baseStamina = SourcePlayer.m_baseStamina;
            PlayerComponent.m_wakeupTime = SourcePlayer.m_wakeupTime;
            PlayerComponent.m_guardianPowerCooldown = SourcePlayer.m_guardianPowerCooldown;
            PlayerComponent.m_scrollAmountThreshold = SourcePlayer.m_scrollAmountThreshold;
            PlayerComponent.m_autoRun = SourcePlayer.m_autoRun;
            PlayerComponent.m_unarmedWeapon = SourcePlayer.m_unarmedWeapon;
            PlayerComponent.m_damageModifiers = SourcePlayer.m_damageModifiers;

        }

        private void GetSharedName(GameObject source)
        {
            if (!source.TryGetComponent(out Character component)) return;
            CreatureSharedName = component.m_name;
            if (Group.IsNullOrWhiteSpace()) Group = component.m_group;
        }

        private void SetDamageModifiers(GameObject source)
        {
            if (!source.TryGetComponent(out Character component)) return;
            var mods = new List<HitData.DamageModPair>();
            foreach (HitData.DamageType mod in Enum.GetValues(typeof(HitData.DamageType)))
            {
                var modifier = component.m_damageModifiers.GetModifier(mod);
                mods.Add(new HitData.DamageModPair()
                {
                    m_type = mod,
                    m_modifier = modifier is HitData.DamageModifier.Immune
                        ? HitData.DamageModifier.VeryResistant
                        : modifier
                });
            }

            StatusEffect.m_mods = mods;
        }

        public void Setup()
        {
            var source = IsCustom ? SourceGameObject : FindPrefab(SourcePrefabName);
            if (source == null) return;
            Prefab = Instantiate(source, m_root.transform, false);
            if (OverrideName.IsNullOrWhiteSpace())
            {
                Prefab.name = "Shapeshift_" + source.name;
            }
            else
            {
                Prefab.name = "Shapeshift_" + OverrideName;
            }
            PrefabName = Prefab.name;
            if (Prefab.Convert<Humanoid, Player>() is not { } player)
            {
                if (Prefab.Convert<Character, Player>() is not { } character) return;
                player = character;
            }

            PlayerComponent = player;
            GetSharedName(source);
            CreateStatusEffect();
            SetDamageModifiers(source);
            CopyPlayerValues();
            Prefab.Copy<Talker>(m_playerPrefab);
            Prefab.Copy<Skills>(m_playerPrefab);
            Prefab.Copy<PlayerController>(m_playerPrefab);
            Prefab.Remove<MonsterAI>();
            Prefab.Remove<AnimalAI>();
            Prefab.Remove<CharacterDrop>();
            Prefab.Remove<NpcTalk>();
            Prefab.Remove<Growup>();
            Prefab.Remove<Tameable>();
            Prefab.Remove<Procreation>();
            Prefab.GetComponent<ZNetView>().m_persistent = false;
            PlayerComponent.m_faction = Character.Faction.Players;
            PlayerComponent.m_boss = false;
            PlayerComponent.m_bossEvent = "";
            PlayerComponent.m_defeatSetGlobalKey = "";
            if (Prefab.GetComponentInChildren<LevelEffects>() is { } levelEffects)
            {
                levelEffects.gameObject.Remove<LevelEffects>();
            }

            AddItems(PlayerComponent.m_defaultItems);
            AddItems(PlayerComponent.m_randomWeapon);
            AddItems(PlayerComponent.m_randomArmor);
            AddItems(PlayerComponent.m_randomShield);
            if (PlayerComponent.m_randomSets != null)
            {
                foreach (var set in PlayerComponent.m_randomSets)
                {
                    AddItems(set.m_items);
                }
            }

            if (PlayerComponent.m_randomItems != null)
            {
                foreach (var itemSet in PlayerComponent.m_randomItems)
                {
                    AllItems[itemSet.m_prefab.name] = itemSet.m_prefab;
                }
            }

            ReplaceAnimator();
            if (Prefab.TryGetComponent(out VisEquipment visEquipment) && visEquipment.m_bodyModel == null)
            {
                var model = Prefab.GetComponentInChildren<SkinnedMeshRenderer>();
                visEquipment.m_bodyModel = model;
            }

            if (Prefab.GetComponentInChildren<Sadle>(true) is { } saddle)
            {
                saddle.gameObject.Convert<Sadle, PlayerSaddle>();
                saddle.gameObject.SetActive(true);
            }
            
            if (GenerateItem)
            {
                if (UseItem.IsNullOrWhiteSpace() || !EnableUseItem)
                {
                    if (CreateItem() is not { } item || !item.TryGetComponent(out ItemDrop useItemDrop)) return;
                    m_itemToCreatures[useItemDrop.m_itemData.m_shared.m_name] = this;
                    ConsumeItem = useItemDrop;
                }
                else
                {
                    if (FindPrefab(UseItem) is not { } useItem || !useItem.TryGetComponent(out ItemDrop useItemDrop)) return;
                    m_itemToCreatures[useItemDrop.m_itemData.m_shared.m_name] = this;
                    StatusEffect.m_icon = useItemDrop.m_itemData.GetIcon();
                    useItemDrop.m_itemData.m_shared.m_consumeStatusEffect = StatusEffect;
                }
            }

            OnSetupFinish?.Invoke(this);
            m_creatures[PrefabName] = this;
            m_sourceToCreatures[OverrideName.IsNullOrWhiteSpace() ? SourcePrefabName : OverrideName] = this;
        }
        
        private GameObject? CreateItem()
        {
            if (FindPrefab(NewItem) is not { } source) return null;
            var prefab = Instantiate(source, m_root.transform, false);
            prefab.name = PrefabName + "_item";
            foreach (Transform child in prefab.transform)
            {
                child.localScale *= NewItemScale;
                if (child.TryGetComponent(out Light light))
                {
                    light.range *= NewItemScale;
                }
            }
            if (!prefab.TryGetComponent(out ItemDrop component)) return null;
            component.m_itemData.m_shared.m_name = "$" + prefab.name.ToLower();
            component.m_itemData.m_shared.m_description = "$" + prefab.name.ToLower() + "_desc";
            component.m_itemData.m_shared.m_questItem = false;
            component.m_itemData.m_shared.m_itemType = ItemDrop.ItemData.ItemType.Misc;
            component.m_itemData.m_shared.m_maxStackSize = 20;
            StatusEffect.m_icon = component.m_itemData.GetIcon();
            component.m_itemData.m_shared.m_consumeStatusEffect = StatusEffect;
            return prefab;
        }

        private void ReplaceAnimator()
        {
            if (!UsePlayerAnimator) return;
            var controller = Prefab.GetComponentInChildren<Animator>();
            var playerAnimator = m_playerPrefab.GetComponentInChildren<Animator>();
            controller.runtimeAnimatorController = playerAnimator.runtimeAnimatorController;
        }

        private bool CanAttack(Humanoid instance)
        {
            var weapon = instance.GetCurrentWeapon();
            if (RequireRanged && (weapon == null ||
                                  weapon.m_shared.m_skillType is not Skills.SkillType.Bows
                                      or Skills.SkillType.Crossbows))
            {
                instance.Message(MessageHud.MessageType.Center, "$msg_require_ranged");
                return false;
            }

            if (RequireRanged && instance.GetAmmoItem() == null)
            {
                instance.Message(MessageHud.MessageType.Center, "$msg_outof " + weapon.m_shared.m_ammoType);
                return false;
            }

            if (RequireWeapon && (weapon == null || weapon.m_shared.m_skillType is Skills.SkillType.Unarmed))
            {
                instance.Message(MessageHud.MessageType.Center, "$msg_require_melee");
                return false;
            }

            return true;

        }

        [Description("To use during OnStartAttack")]
        public bool OverrideAttack(Humanoid instance, bool secondary, string primaryAttack, string secondaryAttack = "")
        {
            if (instance is not Player player) return false;
            if (!CanAttack(instance)) return false;
            if (secondaryAttack.IsNullOrWhiteSpace()) secondaryAttack = primaryAttack;
            if (instance.InAttack() && !instance.HaveQueuedChain() || instance.InDodge() || !instance.CanMove() ||
                instance.IsKnockedBack() || instance.IsStaggering() || instance.InMinorAction())
            {
                return false;
            }

            if (!AllItems.TryGetValue(secondary ? secondaryAttack : primaryAttack, out GameObject itemPrefab))
                return false;
            if (!itemPrefab.TryGetComponent(out ItemDrop component)) return false;
            return DoAttack(player, component.m_itemData.Clone(), secondary);
        }

        [Description("To use during OnSetControls")]
        public void OverrideSetControls(Player instance, bool block, bool jump, string blockAttack,
            string landAttack = "", string takeOffAttack = "")
        {
            if (CanFly && jump)
            {
                if (instance.IsFlying())
                {
                    if (!AllItems.TryGetValue(landAttack, out GameObject landPrefab) ||
                        !landPrefab.TryGetComponent(out ItemDrop component)) return;
                    DoAttack(instance, component.m_itemData.Clone());
                }
                else
                {
                    if (!AllItems.TryGetValue(takeOffAttack, out GameObject takeOffPrefab) ||
                        !takeOffPrefab.TryGetComponent(out ItemDrop component)) return;
                    DoAttack(instance, component.m_itemData.Clone());
                }
            }
            else if (block)
            {
                if (!CanAttack(instance)) return;
                if (!AllItems.TryGetValue(blockAttack, out GameObject blockPrefab) ||
                    !blockPrefab.TryGetComponent(out ItemDrop component)) return;
                DoAttack(instance, component.m_itemData.Clone());
            }
        }

        [Description("To use during OnDodge")]
        public void OverrideDodge(Player instance, string leftDodge, string rightDodge)
        {
            bool dodgeRight = true;

            if (ZInput.GetButton("Left"))
            {
                dodgeRight = false;
            }
            else if (!ZInput.GetButton("Right") && ZInput.GetButton("Backward"))
            {
                dodgeRight = false;
            }

            if (!AllItems.TryGetValue(dodgeRight ? rightDodge : leftDodge, out GameObject item) ||
                !item.TryGetComponent(out ItemDrop component)) return;
            DoAttack(instance, component.m_itemData.Clone(), false);
        }

        [Description("To use during OnAttachArmor")]
        public List<GameObject> OverrideAttachArmor(VisEquipment instance, params string[] itemNames)
        {
            List<GameObject> result = new();
            foreach (var name in itemNames)
            {
                var prefab = AttachSkin(instance, name);
                if (prefab == null) continue;
                result.Add(prefab);
            }

            return result;
        }

        private bool DoAttack(Player instance, ItemDrop.ItemData item, bool secondary = false)
        {
            var weapon = instance.GetCurrentWeapon();
            var ammo = instance.GetAmmoItem();
            if (instance.m_currentAttack != null)
            {
                instance.m_currentAttack.Stop();
                instance.m_previousAttack = instance.m_currentAttack;
                instance.m_currentAttack = null;
            }

            Attack attack = item.m_shared.m_attack.Clone();
            if (weapon != null)
            {
                item.m_shared.m_skillType = weapon.m_shared.m_skillType;
            }
            else
            {
                item.m_shared.m_skillType = Skills.SkillType.Unarmed;
            }

            if (!attack.Start(instance, instance.m_body, instance.m_zanim, instance.m_animEvent,
                    instance.m_visEquipment, item, instance.m_previousAttack, instance.m_timeSinceLastAttack,
                    instance.GetAttackDrawPercentage()))
            {
                return false;
            }

            if (RequireRanged) instance.GetInventory().RemoveItem(ammo, 1);
            instance.ClearActionQueue();
            instance.StartAttackGroundCheck();
            instance.m_currentAttack = attack;
            instance.m_currentAttackIsSecondary = secondary;
            instance.m_lastCombatTimer = 0.0f;
            return true;
        }

        [Description("To use during OnAttachArmor or OnAttachItem")]
        public GameObject? AttachSkin(VisEquipment instance, string itemName)
        {
            if (!AllItems.TryGetValue(itemName, out GameObject item)) return null;
            var attach = item.transform.Find("attach_skin");
            if (attach == null) return null;
            GameObject prefab =
                Instantiate(attach.gameObject, instance.m_bodyModel.transform.parent);
            prefab.SetActive(true);
            prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                renderer.rootBone = instance.m_bodyModel.rootBone;
                renderer.bones = instance.m_bodyModel.bones;
            }

            VisEquipment.CleanupInstance(prefab);
            VisEquipment.EnableEquippedEffects(prefab);
            return prefab;
        }

        [Description("To use during OnAttachArmor or OnAttachItem")]
        public GameObject? Attach(VisEquipment instance, bool leftHand, string itemName,
            string attachTransform = "attach")
        {
            if (!AllItems.TryGetValue(itemName, out GameObject item)) return null;
            var attach = item.transform.Find(attachTransform);
            if (attach == null) return null;
            GameObject prefab = Instantiate(attach.gameObject,
                leftHand ? instance.m_leftHand : instance.m_rightHand);
            prefab.SetActive(true);
            prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            prefab.transform.localScale = new Vector3(0.01f, 0.01f, 0.01f);
            VisEquipment.CleanupInstance(prefab);
            VisEquipment.EnableEquippedEffects(prefab);
            return prefab;
        }

        private void CreateStatusEffect()
        {
            var status = ScriptableObject.CreateInstance<SE_Shapeshift>();
            status.m_data = this;
            status.m_ttl = Duration;
            status.name = "SE_" + PrefabName.ToLower();
            status.m_name = "$label_shapeshift";
            status.m_tooltip = "$label_shapeshift_desc " +
                               (CreatureSharedName.IsNullOrWhiteSpace() ? OverrideName : CreatureSharedName);

            status.m_doneEffects.m_effectPrefabs = new[]
            {
                new EffectList.EffectData()
                    { m_prefab = FindPrefab("vfx_spawn") },
                new EffectList.EffectData()
                    { m_prefab = FindPrefab("sfx_spawn") }
            };
            status.m_spawnEffects = new EffectList()
            {
                m_effectPrefabs = new[]
                {
                    new EffectList.EffectData()
                    {
                        m_prefab = FindPrefab("vfx_prespawn"),
                        m_attach = true,
                    },
                    new EffectList.EffectData()
                    {
                        m_prefab = FindPrefab("sfx_prespawn"),
                        m_attach = true,
                    },
                    new EffectList.EffectData()
                    {
                        m_prefab = FindPrefab("fx_GP_Activation")
                    }
                }
            };
            status.m_stopEffects = status.m_doneEffects;
            status.m_stopEffects = status.m_doneEffects;
            status.m_activationAnimation = "gpower";
            if (CanFly)
            {
                status.m_fallDamageModifier = -1f;
            }

            StatusEffect = status;

            if (FindPrefab("HealthUpgrade_GDKing") is { } itemPrefab && itemPrefab.TryGetComponent(out ItemDrop item))
            {
                StatusEffect.m_icon = item.m_itemData.GetIcon();
            }
            
            
            OnCreateStatusEffect?.Invoke(this);
        }

        [Description("Transform into creature, destroys local player and spawns again as creature, transfers player data")]
        public Player? ShapeShift()
        {
            if (Player.m_localPlayer == null) return null;
            Game.instance.m_playerProfile.SavePlayerData(Player.m_localPlayer);
            var position = Player.m_localPlayer.transform.position;
            Player.m_localPlayer.OnDisable();
            ZNetScene.instance.Destroy(Player.m_localPlayer.gameObject);
            ZNet.instance.SetCharacterID(ZDOID.None);
            var prefab = Instantiate(Prefab, position, Quaternion.identity);
            Player component = prefab.GetComponent<Player>();
            component.SetLocalPlayer();
            Game.instance.m_playerProfile.LoadPlayerData(component);
            ZNet.instance.SetCharacterID(component.GetZDOID());
            component.OnSpawned(false);
            OnSpawn?.Invoke(this, prefab);
            GameCamera.instance.m_maxDistance = CameraMaxDistance;
            m_currentCreature = SourcePrefabName;
            m_currentModel = PrefabName;
            return component;
        }

        [Description("Transforms back to player model, destroys local player and spawns again as human, transfers player data")]
        public static Player? Revert()
        {
            if (!Player.m_localPlayer) return null;
            Game.instance.m_playerProfile.SavePlayerData(Player.m_localPlayer);
            var position = Player.m_localPlayer.transform.position;
            Player.m_localPlayer.OnDisable();
            ZNetScene.instance.Destroy(Player.m_localPlayer.gameObject);
            ZNet.instance.SetCharacterID(ZDOID.None);
            Player component = Instantiate(m_playerPrefab, position, Quaternion.identity)
                .GetComponent<Player>();
            component.SetLocalPlayer();
            Game.instance.m_playerProfile.LoadPlayerData(component);
            ZNet.instance.SetCharacterID(component.GetZDOID());
            component.OnSpawned(false);
            m_currentModel = "";
            GameCamera.instance.m_maxDistance = m_defaultCameraMaxDistance;
            m_currentCreature = "";
            return component;
        }
    }
    
    [PublicAPI]
    public class LocalizeKey
    {
        private static readonly List<LocalizeKey> keys = new();

        public readonly string Key;
        public readonly Dictionary<string, string> Localizations = new();

        public LocalizeKey(string key)
        {
            Key = key.Replace("$", "");
            keys.Add(this);
        }

        public void Alias(string alias)
        {
            Localizations.Clear();
            if (!alias.Contains("$"))
            {
                alias = $"${alias}";
            }

            Localizations["alias"] = alias;
            Localization.instance.AddWord(Key, Localization.instance.Localize(alias));
        }

        public LocalizeKey English(string key) => addForLang("English", key);
        public LocalizeKey Swedish(string key) => addForLang("Swedish", key);
        public LocalizeKey French(string key) => addForLang("French", key);
        public LocalizeKey Italian(string key) => addForLang("Italian", key);
        public LocalizeKey German(string key) => addForLang("German", key);
        public LocalizeKey Spanish(string key) => addForLang("Spanish", key);
        public LocalizeKey Russian(string key) => addForLang("Russian", key);
        public LocalizeKey Romanian(string key) => addForLang("Romanian", key);
        public LocalizeKey Bulgarian(string key) => addForLang("Bulgarian", key);
        public LocalizeKey Macedonian(string key) => addForLang("Macedonian", key);
        public LocalizeKey Finnish(string key) => addForLang("Finnish", key);
        public LocalizeKey Danish(string key) => addForLang("Danish", key);
        public LocalizeKey Norwegian(string key) => addForLang("Norwegian", key);
        public LocalizeKey Icelandic(string key) => addForLang("Icelandic", key);
        public LocalizeKey Turkish(string key) => addForLang("Turkish", key);
        public LocalizeKey Lithuanian(string key) => addForLang("Lithuanian", key);
        public LocalizeKey Czech(string key) => addForLang("Czech", key);
        public LocalizeKey Hungarian(string key) => addForLang("Hungarian", key);
        public LocalizeKey Slovak(string key) => addForLang("Slovak", key);
        public LocalizeKey Polish(string key) => addForLang("Polish", key);
        public LocalizeKey Dutch(string key) => addForLang("Dutch", key);
        public LocalizeKey Portuguese_European(string key) => addForLang("Portuguese_European", key);
        public LocalizeKey Portuguese_Brazilian(string key) => addForLang("Portuguese_Brazilian", key);
        public LocalizeKey Chinese(string key) => addForLang("Chinese", key);
        public LocalizeKey Japanese(string key) => addForLang("Japanese", key);
        public LocalizeKey Korean(string key) => addForLang("Korean", key);
        public LocalizeKey Hindi(string key) => addForLang("Hindi", key);
        public LocalizeKey Thai(string key) => addForLang("Thai", key);
        public LocalizeKey Abenaki(string key) => addForLang("Abenaki", key);
        public LocalizeKey Croatian(string key) => addForLang("Croatian", key);
        public LocalizeKey Georgian(string key) => addForLang("Georgian", key);
        public LocalizeKey Greek(string key) => addForLang("Greek", key);
        public LocalizeKey Serbian(string key) => addForLang("Serbian", key);
        public LocalizeKey Ukrainian(string key) => addForLang("Ukrainian", key);

        private LocalizeKey addForLang(string lang, string value)
        {
            Localizations[lang] = value;
            if (Localization.instance.GetSelectedLanguage() == lang)
            {
                Localization.instance.AddWord(Key, value);
            }
            else if (lang == "English" && !Localization.instance.m_translations.ContainsKey(Key))
            {
                Localization.instance.AddWord(Key, value);
            }

            return this;
        }

        [HarmonyPriority(Priority.LowerThanNormal)]
        internal static void AddLocalizedKeys(Localization __instance, string language)
        {
            foreach (LocalizeKey key in keys)
            {
                if (key.Localizations.TryGetValue(language, out string Translation) ||
                    key.Localizations.TryGetValue("English", out Translation))
                {
                    __instance.AddWord(key.Key, Translation);
                }
                else if (key.Localizations.TryGetValue("alias", out string alias))
                {
                    __instance.AddWord(key.Key, Localization.instance.Localize(alias));
                }
            }
        }
    }
    
    [Description("To load default creatures in the game, with all data setup, modify data after")]
    public void LoadDefaultCreatures()
    {
        var Boar = new CreatureForm("Boar")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "boar_base_attack"),
        };
        var Piggy = new CreatureForm("Boar_piggy")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "boar_base_attack"),
            OnSetupFinish = data =>
            {
                if (Boar.Prefab.GetComponentInChildren<Animator>() is not { } boarAnimator) return;
                if (data.Prefab.GetComponentInChildren<Animator>() is not { } piggyAnimator) return;
                piggyAnimator.runtimeAnimatorController = boarAnimator.runtimeAnimatorController;
                foreach (var kvp in Boar.AllItems) data.AllItems[kvp.Key] = kvp.Value;
            }
        };
        var Neck = new CreatureForm("Neck")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "Neck_BiteAttack"),
        };
        var Greyling = new CreatureForm("Greyling")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "Greyling_attack"),
            HeadTransform = "head"
        };
        var Eikthyr = new CreatureForm("Eikthyr")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Eikthyr_antler", "Eikthyr_charge"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Eikthyr_stomp"),
        };
        var Deer = new CreatureForm("Deer")
        {
            OnEquipItem = (data, instance, item) =>
            {
                if (item.m_shared.m_itemType is not ItemDrop.ItemData.ItemType.Helmet) return;
                var antlers = new List<string> { "Antler 01", "Antlers 04", "Antlers 05" };
                var objects = new List<GameObject>();
                foreach (var antler in antlers)
                {
                    if (Utils.FindChild(instance.transform, antler) is not { } obj) continue;
                    objects.Add(obj.gameObject);
                    obj.gameObject.SetActive(false);
                }

                objects[Random.Range(0, objects.Count)].SetActive(true);
                if (instance.GetComponentInChildren<LevelEffects>() is { } component)
                {
                    var setup = component.m_levelSetups[0];
                    component.transform.localScale = new Vector3(setup.m_scale, setup.m_scale, setup.m_scale);
                }
            },
            OnUnEquipItem = (data, instance, item) =>
            {
                if (item.m_shared.m_itemType is not ItemDrop.ItemData.ItemType.Helmet) return;
                var antlers = new List<string> { "Antler 01", "Antlers 04", "Antlers 05" };
                foreach (var antler in antlers)
                {
                    if (Utils.FindChild(instance.transform, antler) is not { } obj) continue;
                    obj.gameObject.SetActive(false);
                }

                if (instance.GetComponentInChildren<LevelEffects>() is { } component)
                {
                    var setup = component.m_levelSetups[1];
                    component.transform.localScale = new Vector3(setup.m_scale, setup.m_scale, setup.m_scale);
                }
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_runStaminaDrainModifier = -0.5f; }
        };
        var Ghost = new CreatureForm("Ghost")
        {
            UsePlayerAnimator = true,
            HideWeapons = false,
            HideArmor = false,
            HideHelmet = false
        };

        var Greydwarf = new CreatureForm("Greydwarf")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Greydwarf_attack", "Greydwarf_throw"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Greydwarf_attack"),
        };
        var GreydwarfShaman = new CreatureForm("Greydwarf_Shaman")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Greydwarf_shaman_attack", "Greydwarf_shaman_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Greydwarf_shaman_heal"),
        };
        var GreydwarfBrute = new CreatureForm("Greydwarf_Elite")
        {
            RequireWeapon = true,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Greydwarf_elite_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Greydwarf_elite_attack")
        };
        var Troll = new CreatureForm("Troll")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "troll_punch", "troll_groundslam"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "troll_throw"),
        };
        var Skeleton = new CreatureForm("Skeleton")
        {
            UsePlayerAnimator = true,
            HideWeapons = false,
            HideArmor = false,
        };
        var SkeletonHildir = new CreatureForm("Skeleton_Hildir")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "skeleton_sword_hildir", "skeleton_hildir_firenova"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "skeleton_sword_hildir"),
            OnAttachItem = (data, visEq, helmet) => helmet ? null : data.Attach(visEq, false, "skeleton_sword_hildir"),
        };
        var SkeletonPoison = new CreatureForm("Skeleton_Poison")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "skeleton_mace"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "skeleton_mace"),
            OnAttachItem = (data, visEq, helmet) => helmet ? null : data.Attach(visEq, false, "skeleton_mace"),
        };
        var Elder = new CreatureForm("gd_king")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "gd_king_stomp", "gd_king_rootspawn"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "gd_king_shoot"),
            Group = Character.Faction.ForestMonsters.ToString()
        };
        var Abomination = new CreatureForm("Abomination")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Abomination_attack1", "Abomination_attack2"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Abomination_attack3"),
            HeadTransform = "head",
        };
        var Leech = new CreatureForm("Leech")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "Leech_BiteAttack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Leech_BiteAttack"),
            WaterCreature = true,
        };
        var Wraith = new CreatureForm("Wraith")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "wraith_melee"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "wraith_melee"),
            CanFly = true
        };
        var Draugr = new CreatureForm("Draugr")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "draugr_axe"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "draugr_axe"),
            OnAttachItem = (data, visEq, helmet) => helmet ? null : data.Attach(visEq, false, "draugr_axe"),
        };
        var DraugrRanged = new CreatureForm("Draugr_Ranged")
        {
            RequireWeapon = true,
            RequireRanged = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "draugr_bow"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "draugr_bow"),
            OnAttachItem = (data, visEq, helmet) => helmet ? null : data.Attach(visEq, false, "draugr_bow"),
        };
        var DraugrElite = new CreatureForm("Draugr_Elite")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "draugr_sword"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "draugr_sword"),
            OnAttachItem = (data, visEq, helmet) => helmet ? null : data.Attach(visEq, false, "draugr_sword"),
        };
        var Broom = new CreatureForm("BogWitchKvastur")
        {
            HeadTransform = "Shaft",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "BogWitchKvastur_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "BogWitchKvastur_attack")
        };
        var Blob = new CreatureForm("Blob")
        {
            HeadTransform = "Bone.002",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "blob_attack_aoe"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "blob_attack_aoe"),
            OnCreateStatusEffect = data => { data.StatusEffect.m_fallDamageModifier = -1f; }
        };
        var BlobElite = new CreatureForm("BlobElite")
        {
            HeadTransform = "Bone.002",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "blobelite_attack_aoe"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "blobelite_attack_aoe"),
            OnCreateStatusEffect = data => { data.StatusEffect.m_fallDamageModifier = -1f; }
        };
        var Surtling = new CreatureForm("Surtling")
        {
            HeadTransform = "mixamorig:Head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "imp_fireball_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "imp_fireball_attack"),
        };
        var Bonemass = new CreatureForm("Bonemass")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "bonemass_attack_punch", "bonemass_attack_aoe"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "bonemass_attack_throw"),
            OnSetupFinish = data =>
            {
                if (!data.AllItems.TryGetValue("bonemass_attack_throw", out var prefab)) return;
                var newPrefab = Instantiate(prefab, m_root.transform, false);
                newPrefab.name = "bonemass_attack_throw_friendly";
                if (!newPrefab.TryGetComponent(out ItemDrop component)) return;
                if (component.m_itemData.m_shared.m_attack.m_attackProjectile is not { } projectile) return;
                var newProjectile = Instantiate(projectile, m_root.transform, false);
                newProjectile.name = "bonemass_throw_projectile_friendly";
                component.m_itemData.m_shared.m_attack.m_attackProjectile = newProjectile;
                m_prefabsToRegister.Add(newProjectile);
                if (!newProjectile.TryGetComponent(out Projectile projectileComponent)) return;
                if (projectileComponent.m_spawnOnHit is not { } spawnOnHit) return;
                var newSpawnOnHit = Instantiate(spawnOnHit, m_root.transform, false);
                newSpawnOnHit.name = "bonemass_spawn_friendly";
                projectileComponent.m_spawnOnHit = newSpawnOnHit;
                if (!newSpawnOnHit.TryGetComponent(out SpawnAbility spawnAbility)) return;
                List<GameObject> newSpawns = new();
                foreach (var creature in spawnAbility.m_spawnPrefab)
                {
                    if (creature == null) continue;
                    var newName = creature.name + "_bonemass_friendly";
                    var clone = Instantiate(creature, m_root.transform, false);
                    clone.name = newName;
                    if (!clone.TryGetComponent(out Character character)) continue;
                    character.m_faction = Character.Faction.Players;
                    m_prefabsToRegister.Add(clone);
                    newSpawns.Add(clone);
                }

                spawnAbility.m_spawnPrefab = newSpawns.ToArray();
                data.AllItems["bonemass_attack_throw"] = newPrefab;
            }
        };
        var Fenring = new CreatureForm("Fenring")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Fenring_attack_claw", "Fenring_attack_jump"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Fenring_taunt"),
        };
        var FenringCultist = new CreatureForm("Fenring_Cultist")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "Fenring_attack_fireclaw", "Fenring_attack_fireclaw_double"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Fenring_attack_flames"),
            OnSetupFinish = data =>
            {
                foreach (var kvp in Fenring.AllItems) data.AllItems[kvp.Key] = kvp.Value;
            }
        };
        var FenringHildir = new CreatureForm("Fenring_Cultist_Hildir")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "Fenring_attack_iceclaw", "Fenring_attack_iceclaw_double"),
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "Fenring_attack_frost", "Fenring_attack_IceNova" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
        };
        var Wolf = new CreatureForm("Wolf")
        {
            OnStartAttack = (data, instance, secondary) =>
            {
                string attack;
                if (data.AttackIndex == 1)
                {
                    attack = "Wolf_Attack2";
                    data.AttackIndex = 2;
                }
                else if (data.AttackIndex == 2)
                {
                    attack = "Wolf_Attack3";
                    data.AttackIndex = 0;
                }
                else
                {
                    attack = "Wolf_Attack1";
                    data.AttackIndex = 1;
                }

                return data.OverrideAttack(instance, secondary, attack);
            },
            OnSetControls = (data, instance, block, jump) =>
            {
                string attack;
                if (data.AttackIndex == 1)
                {
                    attack = "Wolf_Attack2";
                    data.AttackIndex = 2;
                }
                else if (data.AttackIndex == 2)
                {
                    attack = "Wolf_Attack3";
                    data.AttackIndex = 0;
                }
                else
                {
                    attack = "Wolf_Attack1";
                    data.AttackIndex = 1;
                }

                data.OverrideSetControls(instance, block, jump, attack);
            },
        };
        var WolfCub = new CreatureForm("Wolf_cub")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Wolf_Attack1", "Wolf_Attack2"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Wolf_Attack3"),
            OnSetupFinish = data =>
            {
                if (Wolf.Prefab.GetComponentInChildren<Animator>() is not { } wolfAnimator) return;
                if (data.Prefab.GetComponentInChildren<Animator>() is not { } cubAnimator) return;
                cubAnimator.runtimeAnimatorController = wolfAnimator.runtimeAnimatorController;
                foreach (var kvp in Wolf.AllItems) data.AllItems[kvp.Key] = kvp.Value;
            }
        };
        var Golem = new CreatureForm("StoneGolem")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "stonegolem_attack1_spike", "stonegolem_attack3_spikesweep"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "stonegolem_attack1_spike"),
            OnAttachItem = (data, visEq, helmet) =>
                data.AttachSkin(visEq, helmet ? "StoneGolem_hat" : "StoneGolem_spikes"),
        };
        var Bat = new CreatureForm("Bat")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "bat_melee"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "bat_melee"),
            CanFly = true,
        };
        var Drake = new CreatureForm("Hatchling")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "hatchling_spit_cold"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "hatchling_spit_cold"),
            CanFly = true,
        };
        var Ulv = new CreatureForm("Ulv")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Ulv_attack1_bite", "Ulv_attack2_slash"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Ulv_attack1_bite"),
        };
        var Moder = new CreatureForm("Dragon")
        {
            FlyAcceleration = 10f,
            OnStartAttack = (data, instance, secondary) =>
            {
                if (instance.IsFlying()) return data.OverrideAttack(instance, secondary, "dragon_spit_shotgun");

                return data.OverrideAttack(instance, secondary, "dragon_bite",
                    ZInput.GetButton("Left") ? "dragon_claw_left" : "dragon_claw_right");
            },
            OnSetControls = (data, instance, block, jump) =>
            {
                if (jump)
                {
                    if (instance.IsFlying())
                        instance.Land();
                    else
                        instance.TakeOff();
                }

                if (block)
                    data.OverrideSetControls(instance, block, jump,
                        instance.IsFlying() ? "dragon_spit_shotgun" : "dragon_coldbreath");
            },
            CanFly = true,
            OnGetCameraPosition = (camera, player) =>
            {
                var transform1 = player.m_eye.transform;
                return transform1.position + -transform1.forward * 5f;
            },
            CameraMaxDistance = 30f,
        };
        var Deathsquito = new CreatureForm("Deathsquito")
        {
            OnStartAttack =
                (data, instance, secondary) => data.OverrideAttack(instance, secondary, "Deathsquito_sting"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Deathsquito_sting"),
            CanFly = true,
            InvertLookYaw = true,
        };
        var Goblin = new CreatureForm("Goblin")
        {
            UsePlayerAnimator = true,
            HideWeapons = false,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "GoblinSpear"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "ShieldWood"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "GoblinArmband",
                        "GoblinShoulders"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "GoblinLegband", "GoblinLoin"),
                    _ => new List<GameObject>()
                };
            },
        };
        var GoblinBrute = new CreatureForm("GoblinBrute")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "GoblinBrute_Attack", "GoblinBrute_RageAttack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "GoblinBrute_Taunt"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "GoblinBrute_ExecutionerCap")
                    : data.Attach(visEq, false, "GoblinBrute_Attack"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "GoblinBrute_ArmGuard",
                        "GoblinBrute_Backbones", "GoblinBrute_ShoulderGuard"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "GoblinBrute_HipCloth",
                        "GoblinBrute_LegBones"),
                    _ => new List<GameObject>()
                };
            },
        };
        var GoblinShaman = new CreatureForm("GoblinShaman")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "GoblinShaman_attack_fireball", "GoblinShaman_attack_poke"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "GoblinShaman_attack_protect"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "GoblinShaman_Headdress_antlers")
                    : data.Attach(visEq, true, "GoblinShaman_Staff_Feathers", "attach_L_Hand"),
        };
        var GoblinBros = new CreatureForm("GoblinBruteBros")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) =>
            {
                var primaries = new List<string> { "GoblinBruteBros_Attack", "GoblinShaman_attack_fireball_hildir" };
                return data.OverrideAttack(instance, secondary, primaries[Random.Range(0, primaries.Count)],
                    "GoblinBruteBros_RageAttack");
            },
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "GoblinBrute_Taunt", "GolbinShaman_attack_protect_hildir" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            OnAttachItem = (data, visEq, helmet) => helmet ? null : data.Attach(visEq, false, "GoblinBruteBros_Attack"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "GoblinBrute_ArmGuard",
                        "GoblinBrute_Backbones", "GoblinBrute_ShoulderGuard"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "GoblinBrute_HipCloth",
                        "GoblinBrute_LegBones"),
                    _ => new List<GameObject>()
                };
            },
        };
        var BlobTar = new CreatureForm("BlobTar")
        {
            HeadTransform = "Bone.002",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "blobtar_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "blobtar_attack"),
            OnCreateStatusEffect = data => { data.StatusEffect.m_fallDamageModifier = -1f; }
        };
        var Lox = new CreatureForm("Lox")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "lox_bite", "lox_stomp"),
            OnSetControls =
                (data, instance, block, jump) => data.OverrideSetControls(instance, block, jump, "lox_bite"),
        };
        var LoxCalf = new CreatureForm("Lox_Calf")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "lox_bite", "lox_stomp"),
            OnSetControls =
                (data, instance, block, jump) => data.OverrideSetControls(instance, block, jump, "lox_bite"),
            OnSetupFinish = data =>
            {
                if (Lox.Prefab.GetComponentInChildren<Animator>() is not { } loxAnimator) return;
                if (data.Prefab.GetComponentInChildren<Animator>() is not { } calfAnimator) return;
                calfAnimator.runtimeAnimatorController = loxAnimator.runtimeAnimatorController;
                foreach (var kvp in Lox.AllItems) data.AllItems[kvp.Key] = kvp.Value;
            },
        };
        var Yagluth = new CreatureForm("GoblinKing")
        {
            HeadTransform = "Jaw",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "GoblinKing_Beam", "GoblinKing_Meteors"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "GoblinKing_Taunt"),
            CameraMaxDistance = 12f,
        };
        var Hare = new CreatureForm("Hare")
        {
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var Dverger = new CreatureForm("Dverger")
        {
            RequireRanged = true,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "DvergerArbalest_shoot", "Dverger_melee"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Dverger_melee"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "DvergerHairMale")
                    : data.Attach(visEq, false, "DvergerArbalest", "attach_r.hand"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "DvergerSuitArbalest"),
                    _ => new List<GameObject>()
                };
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var DvergerMageFire = new CreatureForm("DvergerMage", "DvergerMageFire")
        {
            RequireWeapon = true,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "DvergerStaffFire_fireball", "DvergerStaffFire_clusterbomb"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Dverger_melee"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "DvergerHairMale")
                    : data.Attach(visEq, false, "DvergerStaffFire", "attach_r.hand"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "DvergerSuitFire"),
                    _ => new List<GameObject>()
                };
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var DvergerMageIce = new CreatureForm("DvergerMage", "DvergerMageIce")
        {
            RequireWeapon = true,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "DvergerStaffIce_icebolt", "DvergerStaffNova"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Dverger_melee"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "DvergerHairMale")
                    : data.Attach(visEq, false, "DvergerStaffIce", "attach_r.hand"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "DvergerSuitIce"),
                    _ => new List<GameObject>()
                };
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var DvergerMageSupport = new CreatureForm("DvergerMage", "DvergerMageSupport")
        {
            RequireWeapon = true,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "DvergerMistile", "DvergerStaffSupport_buff"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "DvergerStaffHeal_heal"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "DvergerHairMale")
                    : data.Attach(visEq, false, "DvergerStaffHeal", "attach_r.hand"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "DvergerSuitSupport"),
                    _ => new List<GameObject>()
                };
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var Chicken = new CreatureForm("Chicken")
        {
            HeadTransform = "head",
        };
        var Hen = new CreatureForm("Hen")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "boar_base_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "boar_base_attack"),
        };
        var Seeker = new CreatureForm("Seeker")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
            {
                if (!instance.IsFlying())
                {
                    var primaries = new List<string> { "seeker_claw_left", "seeker_claw_right" };
                    return data.OverrideAttack(instance, secondary,
                        primaries[Random.Range(0, primaries.Count)], "seeker_groundslam");
                }

                return data.OverrideAttack(instance, secondary, "seeker_groundslam_flying");
            },
            OnSetControls = (data, instance, block, jump) => data.OverrideSetControls(instance, block, jump,
                "seeker_pincers", "seeker_land", "seeker_takeoff"),
            CanFly = true,
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var SeekerBrute = new CreatureForm("SeekerBrute")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "SeekerBrute_bite", "SeekerBrute_groundslam"),
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "SeekerBrute_Taunt", "SeekerBrute_ram" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var Gjall = new CreatureForm("Gjall")
        {
            HeadTransform = "Forehead",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "gjall_attack_spit", "gjall_attack_egg"),
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "gjall_attack_taunt", "gjall_attack_shake" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; },
            OnSetupFinish = data =>
            {
                if (!data.AllItems.TryGetValue("gjall_attack_egg", out var prefab)) return;
                var newPrefab = Instantiate(prefab, m_root.transform, false);
                newPrefab.name = "gjall_attack_egg_friendly";
                if (!newPrefab.TryGetComponent(out ItemDrop component)) return;
                if (component.m_itemData.m_shared.m_attack.m_attackProjectile is not { } projectile) return;
                var newProjectile = Instantiate(projectile, m_root.transform, false);
                newProjectile.name = "gjall_egg_projectile_friendly";
                component.m_itemData.m_shared.m_attack.m_attackProjectile = newProjectile;
                if (!newProjectile.TryGetComponent(out Projectile projectileComponent)) return;
                if (projectileComponent.m_spawnOnHit is not { } spawnOnHit) return;
                var newSpawnOnHit = Instantiate(spawnOnHit, m_root.transform, false);
                newSpawnOnHit.name = "gjall_egg_spawn_friendly";
                projectileComponent.m_spawnOnHit = newSpawnOnHit;
                if (!newSpawnOnHit.TryGetComponent(out SpawnAbility spawnAbility)) return;
                List<GameObject> newSpawns = new();
                foreach (var creature in spawnAbility.m_spawnPrefab)
                {
                    if (creature == null) continue;
                    var newName = creature.name + "_gjall_friendly";
                    var newCreature = Instantiate(creature, m_root.transform, false);
                    newCreature.name = newName;
                    if (!newCreature.TryGetComponent(out Character character)) continue;
                    character.m_faction = Character.Faction.Players;
                    m_prefabsToRegister.Add(newCreature);
                    newSpawns.Add(newCreature);
                }

                spawnAbility.m_spawnPrefab = newSpawns.ToArray();
                data.AllItems["gjall_attack_egg"] = newPrefab;
            },
            CameraMaxDistance = 30f,
            CanFly = true,
        };
        var Tick = new CreatureForm("Tick")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "tick_attack_attach"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "tick_attack_attach"),
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var SeekerBrood = new CreatureForm("SeekerBrood")
        {
            HeadTransform = "head",
            OnStartAttack =
                (data, instance, secondary) => data.OverrideAttack(instance, secondary, "babyseeker_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "babyseeker_attack"),
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; }
        };
        var SeekerQueen = new CreatureForm("SeekerQueen")
        {
            HeadTransform = "jaw",
            OnStartAttack = (data, instance, secondary) =>
            {
                var primaries = new List<string> { "SeekerQueen_Bite", "SeekerQueen_Slap" };
                return data.OverrideAttack(instance, secondary, primaries[Random.Range(0, primaries.Count)],
                    "SeekerQueen_Rush");
            },
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "SeekerQueen_Spit", "SeekerQueen_PierceAOE" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            OnCreateStatusEffect = data => { data.StatusEffect.m_removeMistlandMist = true; },
            CameraMaxDistance = 12f,
            OnSetupFinish = data =>
            {
                if (!data.AllItems.TryGetValue("SeekerQueen_Spit", out var prefab)) return;
                var newPrefab = Instantiate(prefab, m_root.transform, false);
                newPrefab.name = "SeekerQueen_Spit_friendly";
                if (!newPrefab.TryGetComponent(out ItemDrop component)) return;
                if (component.m_itemData.m_shared.m_attack.m_attackProjectile is not { } projectile) return;
                var newProjectile = Instantiate(projectile, m_root.transform, false);
                newProjectile.name = "SeekerQueen_projectile_spit_friendly";
                component.m_itemData.m_shared.m_attack.m_attackProjectile = newProjectile;
                if (!newProjectile.TryGetComponent(out Projectile projectileComponent)) return;
                if (projectileComponent.m_spawnOnHit is not { } spawnOnHit) return;
                var newSpawnOnHit = Instantiate(spawnOnHit, m_root.transform, false);
                newSpawnOnHit.name = "SeekerQueen_Spit_SpawnAbility_friendly";
                projectileComponent.m_spawnOnHit = newSpawnOnHit;
                if (!newSpawnOnHit.TryGetComponent(out SpawnAbility spawnAbility)) return;
                List<GameObject> newSpawns = new();
                foreach (var creature in spawnAbility.m_spawnPrefab)
                {
                    if (creature == null) continue;
                    var newName = creature.name + "_queen_friendly";
                    var newCreature = Instantiate(creature, m_root.transform, false);
                    newCreature.name = newName;
                    if (!newCreature.TryGetComponent(out Character character)) continue;
                    character.m_faction = Character.Faction.Players;
                    m_prefabsToRegister.Add(newCreature);
                    newSpawns.Add(newCreature);
                }

                spawnAbility.m_spawnPrefab = newSpawns.ToArray();
                data.AllItems["SeekerQueen_Spit"] = newPrefab;
            },
        };
        var Morgen = new CreatureForm("Morgen")
        {
            HeadTransform = "Jaw",
            OnStartAttack = (data, instance, secondary) =>
            {
                string attack;
                if (data.AttackIndex == 1)
                {
                    attack = "Morgen_swipe_1";
                    data.AttackIndex = 2;
                }
                else if (data.AttackIndex == 2)
                {
                    attack = "Morgen_swipe_2";
                    data.AttackIndex = 3;
                }
                else if (data.AttackIndex == 3)
                {
                    attack = "Morgen_swipe_3";
                    data.AttackIndex = 4;
                }
                else if (data.AttackIndex == 4)
                {
                    attack = "Morgen_swipe_4";
                    data.AttackIndex = 0;
                }
                else
                {
                    attack = "Morgen_bite";
                    data.AttackIndex = 1;
                }

                return data.OverrideAttack(instance, secondary, attack, "Morgen_bodyslam");
            },
            OnDodge = (data, instance) => data.OverrideDodge(instance, "Morgen_roll_left", "Morgen_roll_right"),
            CameraMaxDistance = 12f,
        };
        var Valkyrie = new CreatureForm("FallenValkyrie")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "fallenvalkyrie_claws", "fallenvalkyrie_spin"),
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "fallenvalkyrie_taunt", "fallenvalkyrie_spit" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            CameraMaxDistance = 16f,
            CanFly = true
        };
        var RedTroll = new CreatureForm("Troll_Summoned")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "troll_summoned_punch", "troll_summoned_groundslam"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "troll_summoned_throw")
        };
        var Asksvin = new CreatureForm("Asksvin")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Asksvin_Bite", "Asksvin_Headbutt"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Asksvin_Pounce"),
        };
        var AsksvinCub = new CreatureForm("Asksvin_hatchling")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "Asksvin_Bite", "Asksvin_Headbutt"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Asksvin_Pounce"),
            OnSetupFinish = data =>
            {
                foreach (var kvp in Asksvin.AllItems) data.AllItems[kvp.Key] = kvp.Value;

                data.Prefab.GetComponentInChildren<Animator>().runtimeAnimatorController =
                    Asksvin.Prefab.GetComponentInChildren<Animator>().runtimeAnimatorController;
            }
        };
        var Volture = new CreatureForm("Volture")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "volture_talons"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "volture_talons"),
            CanFly = true
        };
        var LavaBlob = new CreatureForm("BlobLava")
        {
            HeadTransform = "Bone.002",
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "blobLava_attack_aoe"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "blobLava_attack_aoe"),
            OnCreateStatusEffect = data =>
            {
                data.StatusEffect.m_noSkillDrain = true;
            }
        };
        var Fader = new CreatureForm("Fader")
        {
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) =>
            {
                var primaries = new List<string> { "Fader_Bite", "Fader_Claw_Left", "Fader_Claw_Right" };
                var secondaries = new List<string>
                {
                    "Fader_Fissure", "Fader_Spin", "Fader_Meteors", "Fader_WallOfFire", "Fader_Meteors_Intense",
                    "Fader_Fissure_Intense", "Fader_Flamebreath"
                };
                return data.OverrideAttack(instance, secondary, primaries[Random.Range(0, primaries.Count)],
                    secondaries[Random.Range(0, secondaries.Count)]);
            },
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "Fader_Roar", "Fader_Roar_Intense" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
        };
        var LordReto = new CreatureForm("Charred_Melee_Dyrnwyn")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "charred_dyrnwyn_greatsword_swing", "charred_dyrnwyn_greatsword_thrust"),
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string>
                    { "charred_dyrnwyn_greatsword_feint", "charred_dyrnwyn_greatsword_thrustfeint" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "Charred_Helmet")
                    : data.Attach(visEq, false, "charred_dyrnwyn_greatsword_swing"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "Charred_Breastplate"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "Charred_HipCloth"),
                    _ => new List<GameObject>()
                };
            }
        };
        var CharredArcher = new CreatureForm("Charred_Archer")
        {
            RequireRanged = true,
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "charred_bow", "charred_bow_volley"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "charred_bow"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet ? data.AttachSkin(visEq, "Charred_Helmet") : data.Attach(visEq, false, "charred_bow"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "Charred_Breastplate"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "Charred_HipCloth"),
                    _ => new List<GameObject>()
                };
            },
            OnSetupFinish = data =>
            {
                if (!data.AllItems.TryGetValue("charred_bow", out var prefab)) return;
                var newPrefab = Instantiate(prefab, m_root.transform, false);
                newPrefab.name = "charred_bow_draw";
                if (!newPrefab.TryGetComponent(out ItemDrop component)) return;
                m_prefabsToRegister.Add(newPrefab);
                component.m_itemData.m_shared.m_attack.m_bowDraw = true;
                if (component.m_itemData.m_shared.m_attack.m_attackProjectile is not { } projectile) return;
                var newProjectile = Instantiate(projectile, m_root.transform, false);
                newProjectile.name = "charred_bow_projectile_player";
                m_prefabsToRegister.Add(newProjectile);
                if (!newProjectile.TryGetComponent(out Projectile projectileComponent)) return;
                component.m_itemData.m_shared.m_attack.m_attackProjectile = newProjectile;
                projectileComponent.m_ttl = 20f;
                projectileComponent.m_gravity = 5f;
                data.AllItems["charred_bow"] = newPrefab;
            }
        };
        var CharredWarrior = new CreatureForm("Charred_Melee")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "charred_greatsword_swing", "charred_greatsword_thrust"),
            OnSetControls = (data, instance, block, jump) =>
            {
                var blocks = new List<string> { "charred_greatsword_feint", "charred_greatsword_thrustfeint" };
                data.OverrideSetControls(instance, block, jump, blocks[Random.Range(0, blocks.Count)]);
            },
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "Charred_Helmet")
                    : data.Attach(visEq, false, "charred_greatsword_swing"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "Charred_Breastplate"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "Charred_HipCloth"),
                    _ => new List<GameObject>()
                };
            }
        };
        var CharredWarlock = new CreatureForm("Charred_Mage")
        {
            RequireWeapon = true,
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "charred_magestaff_fire", "charred_magestaff_summon"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "charred_magestaff_fire"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet ? data.AttachSkin(visEq, "Charred_Helmet") : data.Attach(visEq, false, "charred_magestaff_fire"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "Charred_MageCloths"),
                    ItemDrop.ItemData.ItemType.Legs => data.OverrideAttachArmor(visEq, "Charred_HipCloth"),
                    _ => new List<GameObject>()
                };
            },
            OnSetupFinish = data =>
            {
                if (!data.AllItems.TryGetValue("charred_magestaff_summon", out var prefab)) return;
                var newPrefab = Instantiate(prefab, m_root.transform, false);
                newPrefab.name = "charred_magestaff_summon_friendly";
                m_prefabsToRegister.Add(newPrefab);
                if (!newPrefab.TryGetComponent(out ItemDrop component)) return;
                if (component.m_itemData.m_shared.m_attack.m_attackProjectile is not { } projectile) return;
                var newProjectile = Instantiate(projectile, m_root.transform, false);
                newProjectile.name = "charred_magestaff_summoncharred_friendly";
                component.m_itemData.m_shared.m_attack.m_attackProjectile = newProjectile;
                if (!newProjectile.TryGetComponent(out SpawnAbility spawnAbility)) return;
                List<GameObject> newSpawns = new();
                foreach (var creature in spawnAbility.m_spawnPrefab)
                {
                    if (creature == null) continue;
                    var newName = creature.name + "_summoned_friendly";
                    var newCreature = Instantiate(creature, m_root.transform, false);
                    newCreature.name = newName;
                    if (!newCreature.TryGetComponent(out Character character)) continue;
                    character.m_faction = Character.Faction.Players;
                    m_prefabsToRegister.Add(newCreature);
                    newSpawns.Add(newCreature);
                }

                spawnAbility.m_spawnPrefab = newSpawns.ToArray();
                data.AllItems["charred_magestaff_summon"] = newPrefab;
            }
        };
        var CharredTwitcher = new CreatureForm("Charred_Twitcher")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "charred_twitcher_throw", "charred_twitcher_scratch_l"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "charred_twitcher_scratch_r")
        };
        var DvergerAshlands = new CreatureForm("DvergerAshlands")
        {
            RequireRanged = true,
            HeadTransform = "head",
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary,
                "DvergerArbalest_shootAshlands", "Dverger_meleeAshlands"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Dverger_melee"),
            OnAttachItem = (data, visEq, helmet) =>
                helmet
                    ? data.AttachSkin(visEq, "DvergerHairMale_Redbeard")
                    : data.Attach(visEq, false, "DvergerArbalest", "attach_r.hand"),
            OnAttachArmor = (data, visEq, itemType) =>
            {
                return itemType switch
                {
                    ItemDrop.ItemData.ItemType.Chest => data.OverrideAttachArmor(visEq, "DvergerSuitArbalest_Ashlands"),
                    _ => new List<GameObject>()
                };
            }
        };
        var Bonemaw = new CreatureForm("BonemawSerpent")
        {
            OnStartAttack = (data, instance, secondary) =>
                data.OverrideAttack(instance, secondary, "BonemawSerpent_bite", "Bonemaw_serpent_spit"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "BonemawSerpent_taunt"),
            WaterCreature = true,
        };
        var Serpent = new CreatureForm("Serpent")
        {
            OnStartAttack = (data, instance, secondary) => data.OverrideAttack(instance, secondary, "Serpent_attack"),
            OnSetControls = (data, instance, block, jump) =>
                data.OverrideSetControls(instance, block, jump, "Serpent_taunt"),
            WaterCreature = true,
            OnCreateStatusEffect = data => { data.StatusEffect.m_swimStaminaUseModifier = -0.5f; }
        };
    }
}
using HarmonyLib;

namespace Cjayride.SmartShield
{
    internal static class PatchHelpers
    {
        internal static bool IsLocal(Humanoid humanoid)
        {
            return humanoid != null && Player.m_localPlayer != null && humanoid == Player.m_localPlayer;
        }

        internal static bool ModEnabled()
        {
            return ModConfig.Enabled != null && ModConfig.Enabled.Value;
        }

        internal static bool SheathUnequipEnabled()
        {
            return ModEnabled() && ModConfig.UnequipOnSheath != null && ModConfig.UnequipOnSheath.Value;
        }

        internal static bool IsHandWeapon(ItemDrop.ItemData item)
        {
            if (item?.m_shared == null)
            {
                return false;
            }

            ItemDrop.ItemData.ItemType type = item.m_shared.m_itemType;
            return type == ItemDrop.ItemData.ItemType.OneHandedWeapon
                || type == ItemDrop.ItemData.ItemType.Torch
                || type == ItemDrop.ItemData.ItemType.Bow
                || type == ItemDrop.ItemData.ItemType.TwoHandedWeapon
                || type == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft
                || type == ItemDrop.ItemData.ItemType.Tool
                || type == ItemDrop.ItemData.ItemType.Attach_Atgeir;
        }
    }

    /// <summary>
    /// Sheath (R) stashes the left item in m_hiddenLeftItem and draws it on the back.
    /// Clear that after hide; do not unequip the shield in Prefix (that can empty both
    /// hands and make the next R press ShowHandItems instead of hide).
    /// </summary>
    [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.HideHandItems))]
    internal static class PatchHideHandItems
    {
        private static void Prefix()
        {
            ShieldService.BeginHideHandItems();
        }

        private static void Postfix(Humanoid __instance, bool onlyRightHand)
        {
            try
            {
                if (onlyRightHand || !PatchHelpers.IsLocal(__instance) || !PatchHelpers.SheathUnequipEnabled())
                {
                    return;
                }

                ShieldService.RetractShieldWhileSheathed(__instance);
            }
            finally
            {
                ShieldService.EndHideHandItems();
            }
        }
    }

    [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.ShowHandItems))]
    internal static class PatchShowHandItems
    {
        private static void Prefix(Humanoid __instance, bool onlyRightHand)
        {
            if (onlyRightHand || !PatchHelpers.IsLocal(__instance) || !PatchHelpers.SheathUnequipEnabled())
            {
                return;
            }

            ItemDrop.ItemData hiddenLeft = __instance.m_hiddenLeftItem;
            if (hiddenLeft?.m_shared != null &&
                hiddenLeft.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield)
            {
                __instance.m_hiddenLeftItem = null;
            }
        }

        private static void Postfix(Humanoid __instance, bool onlyRightHand)
        {
            if (onlyRightHand || !PatchHelpers.IsLocal(__instance) || !PatchHelpers.ModEnabled())
            {
                return;
            }

            ShieldService.NotifyHandsShown();
            ShieldService.Apply();
        }
    }

    [HarmonyPatch(typeof(Player), "ToggleEquipped")]
    [HarmonyPriority(Priority.First)]
    internal static class PatchToggleEquipped
    {
        private static bool Prefix(Player __instance, ItemDrop.ItemData item, ref bool __result)
        {
            if (!PatchHelpers.IsLocal(__instance) || !PatchHelpers.ModEnabled())
            {
                return true;
            }

            if (!ShieldService.TryHandleShieldHotbar(__instance, item))
            {
                return true;
            }

            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.UseHotbarItem))]
    [HarmonyPriority(Priority.First)]
    internal static class PatchUseHotbarItem
    {
        private static bool Prefix(Player __instance, int index)
        {
            if (!PatchHelpers.IsLocal(__instance) || !PatchHelpers.ModEnabled())
            {
                return true;
            }

            Inventory inventory = __instance.GetInventory();
            if (inventory == null)
            {
                return true;
            }

            ItemDrop.ItemData item = inventory.GetItemAt(index - 1, 0);
            return !ShieldService.TryHandleShieldHotbar(__instance, item);
        }
    }

    [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.EquipItem))]
    internal static class PatchEquipItem
    {
        private static void Postfix(Humanoid __instance, ItemDrop.ItemData item)
        {
            if (!ShieldService.InternalChange && item?.m_shared != null)
            {
                if (item.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield)
                {
                    ShieldService.NotifyPlayerManualShieldOn(__instance);
                }
                else if (PatchHelpers.IsHandWeapon(item))
                {
                    ShieldService.AllowAutoEquipAgain();
                }
            }

            ShieldService.OnLocalEquipmentChanged(__instance);
        }
    }

    [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UnequipItem))]
    internal static class PatchUnequipItem
    {
        private static void Prefix(Humanoid __instance, ItemDrop.ItemData item)
        {
            if (ShieldService.InternalChange || !PatchHelpers.ModEnabled() || !PatchHelpers.IsLocal(__instance))
            {
                return;
            }

            ShieldService.NotifyPlayerUnequippedShield(__instance, item);

            if (!IsThrowableOneHander(item))
            {
                return;
            }

            Attack current = __instance.m_currentAttack;
            if (__instance.InAttack() || (current != null && ReferenceEquals(current.m_weapon, item)))
            {
                ShieldService.NotifyThrownWeapon();
            }
        }

        private static void Postfix(Humanoid __instance)
        {
            ShieldService.OnLocalEquipmentChanged(__instance);
        }

        private static bool IsThrowableOneHander(ItemDrop.ItemData item)
        {
            if (item?.m_shared == null || item.m_shared.m_itemType != ItemDrop.ItemData.ItemType.OneHandedWeapon)
            {
                return false;
            }

            if (item.m_shared.m_skillType == Skills.SkillType.Spears)
            {
                return true;
            }

            return HasProjectile(item.m_shared.m_attack) || HasProjectile(item.m_shared.m_secondaryAttack);
        }

        private static bool HasProjectile(Attack attack)
        {
            return attack != null && attack.m_attackProjectile != null;
        }
    }

    [HarmonyPatch(typeof(Attack), nameof(Attack.OnAttackTrigger))]
    internal static class PatchOnAttackTrigger
    {
        private static void Prefix(Attack __instance)
        {
            if (__instance == null || !PatchHelpers.ModEnabled() || __instance.m_attackProjectile == null)
            {
                return;
            }

            Humanoid humanoid = __instance.m_character as Humanoid;
            if (!PatchHelpers.IsLocal(humanoid))
            {
                return;
            }

            ItemDrop.ItemData weapon = __instance.m_weapon;
            if (weapon?.m_shared == null || weapon.m_shared.m_itemType != ItemDrop.ItemData.ItemType.OneHandedWeapon)
            {
                return;
            }

            ShieldService.NotifyThrownWeapon();
        }
    }
}

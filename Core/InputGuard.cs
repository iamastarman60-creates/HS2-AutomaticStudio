using System;
using System.Collections.Generic;
using HarmonyLib;

namespace AutomaticStudio.Core
{
    internal static class InputGuard
    {
        private static readonly HashSet<object> Active = new HashSet<object>();
        private static bool _installed;

        public static void Set(object owner, bool active)
        {
            if (owner == null) return;
            if (active) Active.Add(owner);
            else Active.Remove(owner);
        }

        public static void Install(string harmonyId)
        {
            if (_installed) return;
            _installed = true;

            var getter = AccessTools.PropertyGetter(typeof(Studio.Studio), nameof(Studio.Studio.isInputNow));
            if (getter == null)
            {
                Plugin.Log?.LogWarning("Studio.isInputNow not found; Studio shortcuts may bleed through.");
                return;
            }

            try
            {
                new Harmony(harmonyId).Patch(
                    getter,
                    postfix: new HarmonyMethod(typeof(InputGuard), nameof(Postfix)));
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Failed to patch Studio.isInputNow: " + ex.Message);
            }
        }

        private static void Postfix(ref bool __result)
        {
            if (Active.Count > 0) __result = true;
        }
    }
}
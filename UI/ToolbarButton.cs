using System;
using System.Runtime.CompilerServices;
using BepInEx;
using KKAPI.Studio.UI.Toolbars;
using UnityEngine;

namespace AutomaticStudio.UI
{
    internal static class ToolbarButton
    {
        public static void Add(BaseUnityPlugin owner, string id, string title, Texture2D icon, Action onClick)
        {
            try
            {
                AddPositioned(owner, id, title, icon, onClick);
                return;
            }
            catch (Exception ex) when (ex is TypeLoadException || ex is MissingMethodException || ex is MissingFieldException)
            {
                Plugin.Log?.LogDebug("ToolbarManager unavailable, falling back to CustomToolbarButtons: " + ex.Message);
            }

#pragma warning disable CS0618
            KKAPI.Studio.UI.CustomToolbarButtons.AddLeftToolbarButton(icon, onClick);
#pragma warning restore CS0618
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddPositioned(BaseUnityPlugin owner, string id, string title, Texture2D icon, Action onClick)
        {
            var button = new SimpleToolbarButton(id, title, () => icon, owner, _ => onClick());
            button.SetDesiredPosition(0, 0);
            ToolbarManager.AddLeftToolbarControl(button);
        }
    }
}
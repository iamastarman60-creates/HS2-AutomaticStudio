using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Studio;
using UnityEngine;

namespace AutomaticStudio.Core
{
    internal static class StudioReflect
    {
        private static readonly Dictionary<string, MethodInfo> MethodCache = new Dictionary<string, MethodInfo>();
        private static readonly Dictionary<string, PropertyInfo> PropCache = new Dictionary<string, PropertyInfo>();
        private static readonly Dictionary<string, FieldInfo> FieldCache = new Dictionary<string, FieldInfo>();

        public static bool InvokeFirst(object target, string methodName, params object[] args)
        {
            if (target == null) return false;
            var type = target.GetType();
            var key = $"{type.FullName}.{methodName}({args.Length})";

            if (!MethodCache.TryGetValue(key, out var mi))
            {
                foreach (var candidate in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (candidate.Name != methodName) continue;
                    var ps = candidate.GetParameters();
                    if (ps.Length >= args.Length && CountRequired(ps) <= args.Length)
                    {
                        mi = candidate;
                        break;
                    }
                }
                MethodCache[key] = mi;
            }

            if (mi == null) return false;

            try
            {
                var ps = mi.GetParameters();
                var finalArgs = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i < args.Length)
                        finalArgs[i] = ConvertArg(args[i], ps[i].ParameterType);
                    else
                        finalArgs[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : GetDefault(ps[i].ParameterType);
                }
                mi.Invoke(target, finalArgs);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug($"StudioReflect.InvokeFirst({key}) failed: {ex.Message}");
                return false;
            }
        }

        public static object InvokeStatic(Type type, string methodName, params object[] args)
        {
            if (type == null) return null;
            var key = $"static:{type.FullName}.{methodName}({args.Length})";
            if (!MethodCache.TryGetValue(key, out var mi))
            {
                foreach (var candidate in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (candidate.Name != methodName) continue;
                    var ps = candidate.GetParameters();
                    if (ps.Length >= args.Length && CountRequired(ps) <= args.Length)
                    {
                        mi = candidate;
                        break;
                    }
                }
                MethodCache[key] = mi;
            }

            if (mi == null) return null;

            try
            {
                var ps = mi.GetParameters();
                var finalArgs = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i < args.Length)
                        finalArgs[i] = ConvertArg(args[i], ps[i].ParameterType);
                    else
                        finalArgs[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : GetDefault(ps[i].ParameterType);
                }
                return mi.Invoke(null, finalArgs);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogDebug($"StudioReflect.InvokeStatic({key}) failed: {ex.Message}");
                return null;
            }
        }

        public static T GetMember<T>(object target, string memberName, T fallback = default)
        {
            if (target == null) return fallback;
            var type = target.GetType();
            var key = $"{type.FullName}.{memberName}";

            if (!PropCache.TryGetValue(key, out var pi))
            {
                pi = AccessTools.Property(type, memberName);
                PropCache[key] = pi;
            }
            if (pi != null)
            {
                try
                {
                    var val = pi.GetValue(target, null);
                    if (val is T typed) return typed;
                    if (val != null) return (T)Convert.ChangeType(val, typeof(T));
                }
                catch { }
            }

            if (!FieldCache.TryGetValue(key, out var fi))
            {
                fi = AccessTools.Field(type, memberName);
                FieldCache[key] = fi;
            }
            if (fi != null)
            {
                try
                {
                    var val = fi.GetValue(target);
                    if (val is T typed) return typed;
                    if (val != null) return (T)Convert.ChangeType(val, typeof(T));
                }
                catch { }
            }

            return fallback;
        }

        public static bool SetMember(object target, string memberName, object value)
        {
            if (target == null) return false;
            var type = target.GetType();
            var key = $"{type.FullName}.{memberName}";

            if (!PropCache.TryGetValue(key, out var pi))
            {
                pi = AccessTools.Property(type, memberName);
                PropCache[key] = pi;
            }
            if (pi != null && pi.CanWrite)
            {
                try
                {
                    pi.SetValue(target, ConvertArg(value, pi.PropertyType), null);
                    return true;
                }
                catch { }
            }

            if (!FieldCache.TryGetValue(key, out var fi))
            {
                fi = AccessTools.Field(type, memberName);
                FieldCache[key] = fi;
            }
            if (fi != null)
            {
                try
                {
                    fi.SetValue(target, ConvertArg(value, fi.FieldType));
                    return true;
                }
                catch { }
            }

            return false;
        }

        public static bool TryGetValidLight(int objectKey, OCILight oci, out Light unityLight)
        {
            unityLight = null;
            if (oci == null) return false;
            var studio = global::Studio.Studio.Instance;
            if (studio == null || studio.dicObjectCtrl == null) return false;
            if (!studio.dicObjectCtrl.TryGetValue(objectKey, out var liveObj) || !ReferenceEquals(liveObj, oci))
                return false;
            if (oci.treeNodeObject == null || oci.guideObject == null)
                return false;

            try
            {
                var l = oci.light;
                if (l == null) return false;
                unityLight = l;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsValidCharacter(int objectKey, OCIChar oci)
        {
            if (oci == null) return false;
            var studio = global::Studio.Studio.Instance;
            if (studio == null || studio.dicObjectCtrl == null) return false;
            if (!studio.dicObjectCtrl.TryGetValue(objectKey, out var liveObj) || !ReferenceEquals(liveObj, oci))
                return false;
            return oci.treeNodeObject != null && oci.charInfo != null;
        }

        public static ObjectCtrlInfo GetPrimaryWorkspaceSelection()
        {
            try
            {
                var ctrl = global::Studio.Studio.Instance?.treeNodeCtrl;
                if (ctrl == null) return null;
                var sel = ctrl.selectObjectCtrl;
                if (sel == null || sel.Length == 0) return null;
                return sel.FirstOrDefault(x => x != null);
            }
            catch
            {
                return null;
            }
        }

        public static void SelectInWorkspace(ObjectCtrlInfo oci)
        {
            if (oci == null || oci.treeNodeObject == null) return;
            try
            {
                var ctrl = global::Studio.Studio.Instance?.treeNodeCtrl;
                if (ctrl == null) return;
                if (!InvokeFirst(ctrl, "SelectSingle", oci.treeNodeObject, true))
                    InvokeFirst(ctrl, "SelectSingle", oci.treeNodeObject);
            }
            catch { }
        }

        public static int GetMaxPatternCount(object chaControl, string ctrlFieldName, int fallback)
        {
            if (chaControl == null) return fallback;
            var ctrl = GetMember<object>(chaControl, ctrlFieldName, null);
            if (ctrl == null) return fallback;

            var mi = AccessTools.Method(ctrl.GetType(), "GetMaxPtn");
            if (mi != null)
            {
                try
                {
                    var res = mi.Invoke(ctrl, null);
                    if (res is int count && count > 0) return count;
                }
                catch { }
            }
            return fallback;
        }

        public static void DisableFkIk(OCIChar chara)
        {
            if (chara == null) return;
            try
            {
                chara.ActiveKinematicMode(OICharInfo.KinematicMode.FK, false, false);
                chara.ActiveKinematicMode(OICharInfo.KinematicMode.IK, false, false);
            }
            catch
            {
                InvokeFirst(chara, "ActiveKinematicMode", OICharInfo.KinematicMode.FK, false, false);
                InvokeFirst(chara, "ActiveKinematicMode", OICharInfo.KinematicMode.IK, false, false);
            }
        }

        private static int CountRequired(ParameterInfo[] ps)
        {
            int count = 0;
            for (int i = 0; i < ps.Length; i++)
                if (!ps[i].HasDefaultValue) count++;
            return count;
        }

        private static object ConvertArg(object arg, Type targetType)
        {
            if (arg == null || targetType.IsInstanceOfType(arg)) return arg;
            if (targetType.IsEnum) return Enum.ToObject(targetType, arg);
            try { return Convert.ChangeType(arg, targetType); }
            catch { return arg; }
        }

        private static object GetDefault(Type t) => t.IsValueType ? Activator.CreateInstance(t) : null;
    }
}
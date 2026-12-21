using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ChronicleClaw
{
    /// <summary>
    /// 单位死亡事件钩子。
    /// 轮询物种计数/Actor 存活表会漏掉“生成后立刻死亡并清尸”的单位（蟹斯拉实测可在同一轮差分前结束），
    /// 因此直接在游戏 Actor.die / dieAndDestroy / dieSimpleNone 后补一刀通知 Chronicler。
    /// 只做只读判断与入史，不修改游戏参数，也不阻断原方法。
    /// </summary>
    internal static class DeathHook
    {
        const string HarmonyId = "com.chronicler.deathhook";
        static bool _installTried;
        static int _patchedCount;

        internal static bool IsActive { get { return _patchedCount > 0; } }
        internal static int Patched { get { return _patchedCount; } }

        internal static void Install()
        {
            if (_installTried) return;
            _installTried = true;

            try
            {
                Type actorType = GameBridge.FindTypePublic("Actor");
                if (actorType == null)
                {
                    Debug.LogWarning("[ChronicleClaw] 死亡钩子未安装：找不到 Actor 类型。");
                    return;
                }

                Harmony harmony = new Harmony(HarmonyId);
                HarmonyMethod postfix = new HarmonyMethod(
                    typeof(DeathHook).GetMethod(nameof(OnActorDied), BindingFlags.Static | BindingFlags.NonPublic));

                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Type attackType = GameBridge.FindTypePublic("AttackType");

                MethodInfo[] targets =
                {
                    ResolveMethod(actorType, flags, "die", 4,
                        attackType == null ? null : new[] { typeof(bool), attackType, typeof(bool), typeof(bool) }),
                    ResolveMethod(actorType, flags, "dieAndDestroy", 1,
                        attackType == null ? null : new[] { attackType }),
                    ResolveMethod(actorType, flags, "dieSimpleNone", 0, Type.EmptyTypes)
                };

                for (int i = 0; i < targets.Length; i++)
                {
                    MethodInfo m = targets[i];
                    if (m == null) continue;

                    try
                    {
                        harmony.Patch(m, postfix: postfix);
                        _patchedCount++;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning("[ChronicleClaw] 死亡钩子补丁失败：" + m.Name + " · " + ex.Message);
                    }
                }

                Debug.Log("[ChronicleClaw] 死亡钩子已挂 " + _patchedCount + " 个 Actor 方法。");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ChronicleClaw] 死亡钩子安装异常：" + ex);
            }
        }

        static MethodInfo ResolveMethod(Type type, BindingFlags flags, string name, int paramCount, Type[] exactTypes)
        {
            try
            {
                if (exactTypes != null)
                {
                    MethodInfo exact = type.GetMethod(name, flags, null, exactTypes, null);
                    if (exact != null) return exact;
                }
            }
            catch { }

            try
            {
                MethodInfo[] methods = type.GetMethods(flags);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m == null || m.Name != name || m.ContainsGenericParameters) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == paramCount) return m;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ChronicleClaw] 死亡方法枚举失败：" + name + " · " + ex.Message);
            }
            return null;
        }

        static void OnActorDied(object __instance, object[] __args)
        {
            // Harmony 已吞掉 Postfix 异常，但这里仍兜一层，绝不能影响游戏原死亡流程。
            try { Chronicler.NotifyActorDeathFromHook(__instance, __args); }
            catch { }
        }
    }
}

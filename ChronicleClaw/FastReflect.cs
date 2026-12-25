using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace ChronicleClaw
{
    /// <summary>
    /// 反射加速层（纯机械提速，不改变任何成员查找顺序与返回值语义）。
    ///
    /// 原底座三大开销：
    /// 1) Call() 每次 GetMethod + MethodInfo.Invoke（不缓存，未命中的方法也每轮重查）；
    /// 2) ReadMember() 每次拼 `t.FullName + "|" + name` 字符串再查字典（每轮上万次 GC 分配）；
    /// 3) SafeFields / FindMemberField / FindType 每次重扫继承链、GetFields() 或遍历 AppDomain 程序集。
    ///
    /// 这里把解析结果缓存成「按 Type 分桶、内层按字符串名」的字典，并为字段/无参属性/无参方法
    /// 生成 DynamicMethod 委托直接 IL 读取（castclass + ldfld / callvirt），避免反射 Invoke 开销；
    /// 若当前运行时不支持 emit（或类型异常），自动回退原生反射闭包。类型布局在运行时不变，缓存安全。
    /// </summary>
    internal static class FastReflect
    {
        internal delegate object GetDel(object target);
        internal delegate bool BoolDel(object target);

        static readonly GetDel NullGet = delegate(object t) { return null; };
        static readonly BoolDel NullBool = delegate(object t) { return false; };

        static readonly object Sync = new object();
        static readonly Dictionary<Type, Dictionary<string, GetDel>> MemberCache = new Dictionary<Type, Dictionary<string, GetDel>>();
        static readonly Dictionary<Type, Dictionary<string, GetDel>> CallCache = new Dictionary<Type, Dictionary<string, GetDel>>();
        static readonly Dictionary<Type, Dictionary<string, BoolDel>> BoolCache = new Dictionary<Type, Dictionary<string, BoolDel>>();
        static readonly Dictionary<Type, Dictionary<string, FieldInfo>> FieldLookupCache = new Dictionary<Type, Dictionary<string, FieldInfo>>();
        static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> PropLookupCache = new Dictionary<Type, Dictionary<string, PropertyInfo>>();
        static readonly Dictionary<Type, Dictionary<BindingFlags, FieldInfo[]>> FieldsCache = new Dictionary<Type, Dictionary<BindingFlags, FieldInfo[]>>();
        static readonly Dictionary<string, Type> TypeCache = new Dictionary<string, Type>();
        static readonly Dictionary<FieldInfo, GetDel> FieldAccCache = new Dictionary<FieldInfo, GetDel>();

        internal static GetDel FieldAccessor(FieldInfo f)
        {
            if (f == null) return NullGet;
            lock (Sync)
            {
                GetDel d;
                if (FieldAccCache.TryGetValue(f, out d)) return d;
                d = BuildFieldDelegate(f);
                FieldAccCache[f] = d;
                return d;
            }
        }

        // ---------------- Type / SafeFields 缓存 ----------------

        internal static Type FindTypeCached(string fullName, Func<string, Type> finder)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            lock (Sync)
            {
                Type t;
                if (TypeCache.TryGetValue(fullName, out t)) return t;
                try { t = finder(fullName); } catch { t = null; }
                TypeCache[fullName] = t;   // 负缓存同样安全：程序集加载在游戏启动期已完成
                return t;
            }
        }

        internal static FieldInfo[] SafeFieldsCached(Type t, BindingFlags flags, Func<Type, BindingFlags, FieldInfo[]> builder)
        {
            if (t == null) return new FieldInfo[0];
            lock (Sync)
            {
                Dictionary<BindingFlags, FieldInfo[]> byFlag;
                FieldInfo[] arr;
                if (FieldsCache.TryGetValue(t, out byFlag) && byFlag.TryGetValue(flags, out arr))
                    return arr;
                try { arr = builder(t, flags); }
                catch { arr = new FieldInfo[0]; }
                if (arr == null) arr = new FieldInfo[0];
                if (byFlag == null)
                {
                    byFlag = new Dictionary<BindingFlags, FieldInfo[]>();
                    FieldsCache[t] = byFlag;
                }
                byFlag[flags] = arr;
                return arr;
            }
        }

        internal static FieldInfo FindFieldCached(Type t, string name, Func<Type, string, FieldInfo> finder)
        {
            if (t == null || name == null) return null;
            lock (Sync)
            {
                Dictionary<string, FieldInfo> inner;
                FieldInfo f;
                if (FieldLookupCache.TryGetValue(t, out inner) && inner.TryGetValue(name, out f)) return f;
                try { f = finder(t, name); } catch { f = null; }
                if (inner == null)
                {
                    inner = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
                    FieldLookupCache[t] = inner;
                }
                inner[name] = f;
                return f;
            }
        }

        internal static PropertyInfo FindPropCached(Type t, string name, Func<Type, string, PropertyInfo> finder)
        {
            if (t == null || name == null) return null;
            lock (Sync)
            {
                Dictionary<string, PropertyInfo> inner;
                PropertyInfo p;
                if (PropLookupCache.TryGetValue(t, out inner) && inner.TryGetValue(name, out p)) return p;
                try { p = finder(t, name); } catch { p = null; }
                if (inner == null)
                {
                    inner = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
                    PropLookupCache[t] = inner;
                }
                inner[name] = p;
                return p;
            }
        }

        // ---------------- 成员读取（ReadMember） ----------------

        internal static object ReadMember(object obj, string name, Func<Type, string, MemberInfo> resolver)
        {
            if (obj == null || name == null) return null;
            Type t = obj.GetType();
            GetDel del;
            lock (Sync)
            {
                Dictionary<string, GetDel> inner;
                if (MemberCache.TryGetValue(t, out inner) && inner.TryGetValue(name, out del))
                    goto invoke;
                if (inner == null)
                {
                    inner = new Dictionary<string, GetDel>(StringComparer.Ordinal);
                    MemberCache[t] = inner;
                }
                del = BuildMemberDelegate(resolver(t, name));
                inner[name] = del;
            }

        invoke:
            try { return del(obj); }
            catch
            {
                // 与原 ReadMember 一致：实例取值异常时移除缓存（例如静态字段换宿主），下次重新解析
                lock (Sync)
                {
                    Dictionary<string, GetDel> inner;
                    if (MemberCache.TryGetValue(t, out inner)) inner.Remove(name);
                }
                return null;
            }
        }

        // ---------------- 无参方法调用（Call） ----------------

        internal static object CallMethod(object obj, string method, Func<Type, string, MethodInfo> resolver)
        {
            if (obj == null || method == null) return null;
            Type t = obj.GetType();
            GetDel del;
            lock (Sync)
            {
                Dictionary<string, GetDel> inner;
                if (CallCache.TryGetValue(t, out inner) && inner.TryGetValue(method, out del))
                    goto invoke;
                if (inner == null)
                {
                    inner = new Dictionary<string, GetDel>(StringComparer.Ordinal);
                    CallCache[t] = inner;
                }
                MethodInfo mi = null;
                try { mi = resolver(t, method); } catch { mi = null; }
                del = mi == null ? NullGet : BuildMethodDelegate(mi);
                inner[method] = del;
            }

        invoke:
            try { return del(obj); }
            catch { return null; }   // 与原 Call 的 catch { return null; } 完全一致
        }

        // ---------------- 布尔直读（零装箱） ----------------

        internal static bool ReadBool(object obj, string name, bool fallback, Func<Type, string, MemberInfo> resolver)
        {
            if (obj == null) return fallback;
            Type t = obj.GetType();
            BoolDel del;
            lock (Sync)
            {
                Dictionary<string, BoolDel> inner;
                if (BoolCache.TryGetValue(t, out inner) && inner.TryGetValue(name, out del))
                    goto invoke;

                if (inner == null)
                {
                    inner = new Dictionary<string, BoolDel>(StringComparer.Ordinal);
                    BoolCache[t] = inner;
                }
                MemberInfo mi = null;
                try { mi = resolver(t, name); } catch { mi = null; }
                bool exact;
                del = BuildBoolDelegate(mi, out exact);
                if (!exact)
                {
                    // 非 bool 类型成员（如 int 0/1）：退回标准 Bool 转换逻辑，不缓存进 BoolCache
                    return FallbackBool(obj, name, fallback, mi);
                }
                inner[name] = del;
            }

        invoke:
            try { return del(obj); } catch { return fallback; }
        }

        static bool FallbackBool(object obj, string name, bool fallback, MemberInfo mi)
        {
            try
            {
                object v = null;
                if (mi is FieldInfo) v = ((FieldInfo)mi).GetValue(obj);
                else if (mi is PropertyInfo) v = ((PropertyInfo)mi).GetValue(obj, null);
                else if (mi is MethodInfo) v = ((MethodInfo)mi).Invoke(obj, null);
                if (v == null) return fallback;
                if (v is bool) return (bool)v;
                return Convert.ToInt32(v) != 0;
            }
            catch { return fallback; }
        }

        static BoolDel BuildBoolDelegate(MemberInfo mi, out bool exact)
        {
            exact = false;
            if (mi == null) return NullBool;
            Type t = mi.DeclaringType;
            try
            {
                if (mi is FieldInfo && ((FieldInfo)mi).FieldType == typeof(bool))
                {
                    DynamicMethod dm = NewDm("bg_", typeof(bool), t);
                    ILGenerator il = dm.GetILGenerator();
                    EmitLoadTarget(il, t);
                    il.Emit(OpCodes.Ldfld, (FieldInfo)mi);
                    il.Emit(OpCodes.Ret);
                    exact = true;
                    return (BoolDel)dm.CreateDelegate(typeof(BoolDel));
                }
                MethodInfo m = mi as MethodInfo;
                if (m == null && mi is PropertyInfo) m = ((PropertyInfo)mi).GetGetMethod(true);
                if (m != null && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0)
                {
                    DynamicMethod dm = NewDm("bm_", typeof(bool), t);
                    ILGenerator il = dm.GetILGenerator();
                    if (!m.IsStatic) EmitLoadTarget(il, t);
                    il.Emit(m.IsStatic ? OpCodes.Call : OpCodes.Callvirt, m);
                    il.Emit(OpCodes.Ret);
                    exact = true;
                    return (BoolDel)dm.CreateDelegate(typeof(BoolDel));
                }
            }
            catch { }
            exact = false;
            return NullBool;
        }

        // ---------------- IL 委托构造 ----------------

        static DynamicMethod NewDm(string prefix, Type retType, Type targetType)
        {
            return new DynamicMethod(
                prefix + (targetType == null ? "" : targetType.Name),
                retType,
                new[] { typeof(object) },
                typeof(FastReflect).Module,
                true);
        }

        static void EmitLoadTarget(ILGenerator il, Type declaringType)
        {
            il.Emit(OpCodes.Ldarg_0);
            if (declaringType != null)
            {
                if (declaringType.IsValueType) il.Emit(OpCodes.Unbox, declaringType);
                else if (declaringType != typeof(object)) il.Emit(OpCodes.Castclass, declaringType);
            }
        }

        internal static GetDel BuildMethodDelegate(MethodInfo m)
        {
            try
            {
                if (m.GetParameters().Length != 0)
                    return delegate(object t) { try { return m.Invoke(m.IsStatic ? null : t, null); } catch { return null; } };
                DynamicMethod dm = NewDm("gm_", typeof(object), m.DeclaringType);
                ILGenerator il = dm.GetILGenerator();
                if (!m.IsStatic) EmitLoadTarget(il, m.DeclaringType);
                il.Emit(m.IsStatic ? OpCodes.Call : OpCodes.Callvirt, m);
                if (m.ReturnType == typeof(void)) il.Emit(OpCodes.Ldnull);
                else if (m.ReturnType.IsValueType) il.Emit(OpCodes.Box, m.ReturnType);
                il.Emit(OpCodes.Ret);
                return (GetDel)dm.CreateDelegate(typeof(GetDel));
            }
            catch
            {
                return delegate(object t)
                {
                    try { return m.Invoke(m.IsStatic ? null : t, null); } catch { return null; }
                };
            }
        }

        static GetDel BuildFieldDelegate(FieldInfo f)
        {
            try
            {
                DynamicMethod dm = NewDm("gf_", typeof(object), f.DeclaringType);
                ILGenerator il = dm.GetILGenerator();
                if (!f.IsStatic) EmitLoadTarget(il, f.DeclaringType);
                il.Emit(f.IsStatic ? OpCodes.Ldsfld : OpCodes.Ldfld, f);
                if (f.FieldType.IsValueType) il.Emit(OpCodes.Box, f.FieldType);
                il.Emit(OpCodes.Ret);
                return (GetDel)dm.CreateDelegate(typeof(GetDel));
            }
            catch
            {
                return delegate(object t) { try { return f.GetValue(f.IsStatic ? null : t); } catch { return null; } };
            }
        }

        static GetDel BuildMemberDelegate(MemberInfo mi)
        {
            if (mi == null) return NullGet;
            FieldInfo f = mi as FieldInfo;
            if (f != null) return BuildFieldDelegate(f);
            PropertyInfo p = mi as PropertyInfo;
            if (p != null)
            {
                MethodInfo g = p.GetGetMethod(true);
                if (g != null && p.GetIndexParameters().Length == 0) return BuildMethodDelegate(g);
                return delegate(object t) { try { return p.GetValue(t, null); } catch { return null; } };
            }
            MethodInfo m = mi as MethodInfo;
            if (m != null) return BuildMethodDelegate(m);
            return NullGet;
        }
    }
}

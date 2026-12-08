using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace CRC3D3.PerfTweaks
{
    /// <summary>パッチを当てるゲームのメソッドを探す</summary>
    internal static class DeclaredMethod
    {
        /// <summary>type 自身が宣言する、引数が parameters で戻り値の無いインスタンスメソッドを返す。見つからなければ MissingMethodException を投げる</summary>
        public static MethodInfo Find(Type type, string name, params Type[] parameters)
        {
            // 基底クラスまで探す形は採らない。ゲームの更新で type がそのメソッドを持たなくなると、基底クラスの同名のメソッド（UI 全体の UIBehaviour.Awake など）に当たる
            var method = AccessTools.DeclaredMethod(type, name, parameters);
            if (method == null || method.IsStatic || method.ReturnType != typeof(void))
                throw new MissingMethodException($"{type.Name}.{name}({string.Join(", ", parameters.Select(p => p.Name))}) が見つかりません");
            return method;
        }
    }
}

using System;
using System.Reflection;
using HarmonyLib;

namespace CRC3D3.PerfTweaks
{
    /// <summary>読むゲームの private フィールドを探す</summary>
    internal static class DeclaredField
    {
        /// <summary>type 自身が宣言する、型が fieldType のインスタンスフィールドを返す。見つからなければ MissingFieldException を投げる</summary>
        public static FieldInfo Find(Type type, string name, Type fieldType)
        {
            var field = AccessTools.DeclaredField(type, name);
            if (field == null || field.IsStatic || field.FieldType != fieldType)
                throw new MissingFieldException($"{type.Name}.{name}（{fieldType.Name}）が見つかりません");
            return field;
        }
    }
}

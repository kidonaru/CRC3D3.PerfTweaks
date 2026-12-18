using System;
using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using kt;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// TBody の private メンバーを読み書きし、体が他の体の IK やゲームの処理とつながっているかを判定する。
    /// 読み書きは System.Linq.Expressions で組んだデリゲートで行い、呼び出しでは割り当てない
    /// </summary>
    internal sealed class BodyLinkState
    {
        private const string LateUpdateAfterCallbackName = "m_onLateUpdateAfterCallback";
        private const string CallbackDictionaryName = "CallBackFlagDic";
        private const string LateUpdateEndName = nameof(TBody.isLateUpdateEnd);
        private static readonly AIKCtrl.IKAttachType[] AttachTypes = (AIKCtrl.IKAttachType[])Enum.GetValues(typeof(AIKCtrl.IKAttachType));
        private static readonly AIKCtrl.IKExecTiming[] ExecTimings = (AIKCtrl.IKExecTiming[])Enum.GetValues(typeof(AIKCtrl.IKExecTiming));

        private readonly FieldInfo _lateUpdateAfterCallbackField;
        private readonly FieldInfo _callbackDictionaryField;
        private readonly PropertyInfo _lateUpdateEndProperty;
        private readonly Func<TBody, Action> _lateUpdateAfterCallback;
        private readonly Func<PermTempAction, int> _callbackCount;
        private readonly Action<TBody, bool> _setLateUpdateEnd;

        private BodyLinkState(FieldInfo lateUpdateAfterCallbackField, FieldInfo callbackDictionaryField, PropertyInfo lateUpdateEndProperty)
        {
            _lateUpdateAfterCallbackField = lateUpdateAfterCallbackField;
            _callbackDictionaryField = callbackDictionaryField;
            _lateUpdateEndProperty = lateUpdateEndProperty;

            // AccessTools.FieldRefAccess は採らない。この環境（HarmonyX 2.9.0、Mono）では誤った値を返した
            var body = Expression.Parameter(typeof(TBody), "body");
            _lateUpdateAfterCallback = Expression.Lambda<Func<TBody, Action>>(
                Expression.Field(body, lateUpdateAfterCallbackField), body).Compile();

            var action = Expression.Parameter(typeof(PermTempAction), "action");
            _callbackCount = Expression.Lambda<Func<PermTempAction, int>>(
                Expression.Property(Expression.Field(action, callbackDictionaryField), nameof(ICollection.Count)), action).Compile();

            var value = Expression.Parameter(typeof(bool), "value");
            _setLateUpdateEnd = Expression.Lambda<Action<TBody, bool>>(
                Expression.Call(body, lateUpdateEndProperty.GetSetMethod(true), value), body, value).Compile();
        }

        /// <summary>
        /// 使う private メンバーを探し、読み書きのデリゲートを組んで返す。見つからないか組めなければ、ログを 1 回出して null を返す
        /// </summary>
        public static BodyLinkState TryCreate()
        {
            try
            {
                var lateUpdateAfterCallback = AccessTools.Field(typeof(TBody), LateUpdateAfterCallbackName);
                if (lateUpdateAfterCallback == null || lateUpdateAfterCallback.IsStatic || lateUpdateAfterCallback.FieldType != typeof(Action))
                    throw new MissingFieldException($"TBody.{LateUpdateAfterCallbackName}（Action）が見つかりません");

                var callbackDictionary = AccessTools.Field(typeof(PermTempAction), CallbackDictionaryName);
                if (callbackDictionary == null || callbackDictionary.IsStatic || !typeof(ICollection).IsAssignableFrom(callbackDictionary.FieldType))
                    throw new MissingFieldException($"kt.PermTempAction.{CallbackDictionaryName}（コレクション）が見つかりません");

                var lateUpdateEnd = AccessTools.Property(typeof(TBody), LateUpdateEndName);
                if (lateUpdateEnd == null || lateUpdateEnd.PropertyType != typeof(bool) || lateUpdateEnd.GetSetMethod(true) == null)
                    throw new MissingMemberException($"TBody.{LateUpdateEndName} のセッターが見つかりません");

                return new BodyLinkState(lateUpdateAfterCallback, callbackDictionary, lateUpdateEnd);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"キャラの体の仕組みを読めなかったため、見えていないキャラの更新の間引きを止めます: {e}");
                return null;
            }
        }

        /// <summary>
        /// 他の体の IK やゲームの処理が、この体の LateUpdate の中で呼ばれるコールバックを待っていれば true。
        /// body は破棄されていないこと
        /// </summary>
        public bool IsLinked(TBody body, bool gameHidden)
        {
            var ik = body.fullBodyIK;
            if (ik != null)
            {
                if (ik.partnerList.Count > 0)
                    return true;
                if ((ik.isIKExec || ik.isNeedAttachTargetUpdatePreExec) && (!gameHidden || !TargetsOnlySelf(ik)))
                    return true;
                var postSolver = ik.onPostSolverUpdate;
                if (postSolver != null && _callbackCount(postSolver) > 0)
                    return true;
            }
            return _callbackCount(body.onLateUpdateEnd) > 0 || _lateUpdateAfterCallback(body) != null;
        }

        private static bool TargetsOnlySelf(FullBodyIKMgr ik)
        {
            var owner = ik.chara;
            if (owner == null)
                return false;

            var found = false;
            foreach (var ctrl in ik.strIKCtrlPair.Values)
            {
                if (!ctrl.IsIKSetting && !ctrl.isNeedAttachTargetUpdatePreExec)
                    continue;
                if (!ctrl.isNeedAttachTargetUpdatePreExec)
                    return false;
                var hasTarget = false;
                foreach (var type in AttachTypes)
                {
                    foreach (var timing in ExecTimings)
                    {
                        var data = ctrl.GetTargetData(type, timing);
                        if (!data.isExistTarget && data.targetChara == null)
                            continue;
                        if (data.targetChara != owner || !data.isExistTarget)
                            return false;
                        hasTarget = true;
                    }
                }
                if (!hasTarget)
                    return false;
                found = true;
            }
            return found;
        }

        /// <summary>LateUpdate を実行し終えた印（isLateUpdateEnd）を書く。Update か LateUpdate を飛ばしたときに、元の処理が書く値を代わりに書く</summary>
        public void SetLateUpdateEnd(TBody body, bool value) => _setLateUpdateEnd(body, value);

        /// <summary>
        /// デリゲートで読み書きした値を、リフレクションで読んだ値と突き合わせる。食い違いがあればその内容を、無ければ null を返す。
        /// isLateUpdateEnd は書き換えて読み戻し、元の値に戻す
        /// </summary>
        public string FindMismatch(TBody body)
        {
            var afterCallback = _lateUpdateAfterCallbackField.GetValue(body);
            if (!ReferenceEquals(_lateUpdateAfterCallback(body), afterCallback))
                return $"{LateUpdateAfterCallbackName} が食い違います";

            var lateUpdateEndMismatch = FindCountMismatch(body.onLateUpdateEnd, nameof(TBody.onLateUpdateEnd));
            if (lateUpdateEndMismatch != null)
                return lateUpdateEndMismatch;
            var ik = body.fullBodyIK;
            if (ik != null)
            {
                var postSolverMismatch = FindCountMismatch(ik.onPostSolverUpdate, nameof(FullBodyIKMgr.onPostSolverUpdate));
                if (postSolverMismatch != null)
                    return postSolverMismatch;
            }

            var original = (bool)_lateUpdateEndProperty.GetValue(body);
            try
            {
                _setLateUpdateEnd(body, !original);
                if ((bool)_lateUpdateEndProperty.GetValue(body) == original)
                    return $"{LateUpdateEndName} のセッターが値を書き換えません";
            }
            finally
            {
                _setLateUpdateEnd(body, original);
            }
            return (bool)_lateUpdateEndProperty.GetValue(body) == original ? null : $"{LateUpdateEndName} を元の値に戻せません";
        }

        private string FindCountMismatch(PermTempAction action, string label)
        {
            if (action == null)
                return null;
            var expected = ((ICollection)_callbackDictionaryField.GetValue(action)).Count;
            var actual = _callbackCount(action);
            return actual == expected ? null : $"{label} のコールバックの数が食い違います（デリゲート {actual}、リフレクション {expected}）";
        }
    }
}

using System;
using System.Collections.Generic;
using Bliss.Core;
using EFT;
using EFT.Quests;
using UnityEngine;

namespace Bliss.Features.Loot
{
    internal static class QuestItems
    {
        private static HashSet<string> _wanted = new HashSet<string>();
        private static Player _for;
        private static float _next;
        private static int _lastCount = -1;

        public static bool Wanted(string templateId) => templateId != null && _wanted.Contains(templateId);

        public static void Refresh(Player me)
        {
            if (me == null) { _wanted.Clear(); _for = null; return; }
            if (ReferenceEquals(me, _for) && Time.time < _next) return;
            _for = me;
            _next = Time.time + 5f;

            var fresh = new HashSet<string>();
            try
            {
                var book = me.QuestController?.Quests;
                if (book != null)
                    foreach (var q in book)
                    {
                        if (q == null || q.QuestStatus != EQuestStatus.Started) continue;
                        Collect(q.GetConditions<ConditionMultipleTargets>(EQuestStatus.AvailableForFinish), q.CompletedConditions, fresh);
                    }
            }
            catch (Exception ex) { Log.ErrorOnce("loot.quests", ex); }

            try
            {
                var data = me.Profile?.QuestsData;
                if (data != null)
                    foreach (var q in data)
                    {
                        if (q == null || q.Status != EQuestStatus.Started || q.Template?.Conditions == null) continue;
                        if (q.Template.Conditions.TryGetValue(EQuestStatus.AvailableForFinish, out var list) && list != null)
                            Collect(list, q.CompletedConditions, fresh);
                    }
            }
            catch (Exception ex) { Log.ErrorOnce("loot.questsdata", ex); }

            _wanted = fresh;
            if (fresh.Count != _lastCount)
            {
                _lastCount = fresh.Count;
                Log.Detail($"Loot: active quests want {fresh.Count} item types");
            }
        }

        private static void Collect(IEnumerable<Condition> conditions, HashSet<MongoID> done, HashSet<string> into)
        {
            if (conditions == null) return;
            foreach (var c in conditions)
            {
                if (!(c is ConditionMultipleTargets mt) || mt.target == null) continue;
                if (done != null && done.Contains(c.id)) continue;
                foreach (var id in mt.target) if (!string.IsNullOrEmpty(id)) into.Add(id);
            }
        }
    }
}

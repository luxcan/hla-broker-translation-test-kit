using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace BrokerTestKit.Engine {
    /// <summary>
    /// Keeps one entity alive at a time: after the last step that needs an object it is deleted on
    /// A, and B must then report it gone before the next step starts. Shared by
    /// <see cref="NativeTestRunner"/> and <see cref="TestCaseRunner"/>.
    ///
    /// "The last step that needs it" comes from the whole input, planned before the run: an object
    /// used again later, or referenced by an object that is still alive, has to stay.
    /// </summary>
    internal sealed class EntityRemover {
        private sealed class ObservedObject {
            public string Label;
            /// <summary>Ids on A that this object came from. It must go once none of them is alive.</summary>
            public HashSet<string> Sources;
        }

        private readonly NativeAgentHost _a;
        private readonly NativeAgentHost _b;
        private readonly RunOptions _opt;
        private readonly string _labelB;

        private readonly Dictionary<string, int> _lastStep = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _targets =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        /// <summary>Ids registered on A and not deleted yet, in registration order.</summary>
        private readonly List<string> _alive = new List<string>();
        /// <summary>B's object handle -&gt; the object, for every object whose removal is still to be seen.</summary>
        private readonly Dictionary<string, ObservedObject> _observed =
            new Dictionary<string, ObservedObject>(StringComparer.Ordinal);

        public EntityRemover(NativeAgentHost a, NativeAgentHost b, string labelB, RunOptions options) {
            _a = a; _b = b; _labelB = labelB; _opt = options;
        }

        // ---------------------------------------------------------------- plan ---

        /// <summary>The object must still exist during this step.</summary>
        public void NeededAt(string id, int step) {
            int last;
            if (!_lastStep.TryGetValue(id, out last) || step > last) _lastStep[id] = step;
        }

        /// <summary><paramref name="target"/> must live as long as <paramref name="id"/>, and goes after it.</summary>
        public void RefersTo(string id, string target) {
            if (id == target) return;
            HashSet<string> targets;
            if (!_targets.TryGetValue(id, out targets)) _targets[id] = targets = new HashSet<string>(StringComparer.Ordinal);
            targets.Add(target);
        }

        /// <summary>Call once all steps and references are in: lifetimes carry over along chains of references.</summary>
        public void CompletePlan() {
            bool changed = true;
            while (changed) {
                changed = false;
                foreach (var kv in _targets) {
                    int last;
                    if (!_lastStep.TryGetValue(kv.Key, out last)) continue;
                    foreach (var target in kv.Value) {
                        int targetLast;
                        if (_lastStep.TryGetValue(target, out targetLast) && targetLast >= last) continue;
                        _lastStep[target] = last;
                        changed = true;
                    }
                }
            }
        }

        // ----------------------------------------------------------------- run ---

        public bool IsRegistered(string id) { return _alive.Contains(id); }

        public void MarkRegistered(string id) { _alive.Add(id); }

        /// <summary>
        /// Remember an object seen on B, so its removal is checked once its sources are deleted.
        /// Without a source on A (it came from an interaction) there is nothing to wait for.
        /// </summary>
        public void Observe(NativeObject o, string label, ICollection<string> sources) {
            if (o == null || sources.Count == 0) return;
            _observed[o.Handle] = new ObservedObject {
                Label = label,
                Sources = new HashSet<string>(sources, StringComparer.Ordinal),
            };
        }

        /// <summary>
        /// Everything else on B when a step went wrong: most likely the step's entity with wrong
        /// values, which must not linger into the next step either.
        /// </summary>
        public void ObserveUnmatched(ICollection<string> sources) {
            foreach (var o in _b.Objects)
                if (!_observed.ContainsKey(o.Handle)) Observe(o, o.Label, sources);
        }

        /// <summary>
        /// Remove what no later step needs and settle it in the result. A removal that does not
        /// reach B fails a step that had passed; a step that already failed or timed out keeps its
        /// own verdict and gets a shorter wait.
        /// </summary>
        public void FinishStep(int step, StepResult result) {
            var due = _alive.FindAll(id => { int last; return !_lastStep.TryGetValue(id, out last) || last <= step; });
            var passed = result.Outcome == Outcome.Pass;
            var problem = Remove(due, passed ? _opt.Timeout : _opt.NegativeTimeout);
            if (problem == null) return;

            if (passed) result.Outcome = Outcome.Fail;
            result.Message += passed ? ", but " + problem : "; also " + problem;
        }

        /// <summary>Delete whatever is left on A when a run ends early. Returns a problem, or null.</summary>
        public string RemoveAll() {
            return Remove(new List<string>(_alive), _opt.NegativeTimeout);
        }

        private string Remove(List<string> ids, TimeSpan budget) {
            string problem = null;
            foreach (var id in ReferrersFirst(ids)) {
                _alive.Remove(id);
                try { _a.Delete(id); } catch (Exception ex) {
                    if (problem == null) problem = "deleting " + id + " failed: " + ex.Message;
                    if (ex is TimeoutException) break;      // the agent hangs; do not wait for it once per object
                }
            }
            return problem ?? WaitUntilGone(budget);
        }

        private string WaitUntilGone(TimeSpan budget) {
            var waiting = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in _observed)
                if (!kv.Value.Sources.Overlaps(_alive)) waiting[kv.Key] = kv.Value.Label;
            foreach (var handle in waiting.Keys) _observed.Remove(handle);

            var sw = Stopwatch.StartNew();
            while (true) {
                foreach (var handle in new List<string>(waiting.Keys))
                    if (_b.IsGone(handle)) waiting.Remove(handle);
                if (waiting.Count == 0) return null;
                if (sw.Elapsed >= budget || _b.HasExited) break;
                Thread.Sleep(10);
            }

            var labels = new List<string>(waiting.Values);
            return string.Join(", ", labels.ToArray()) + (labels.Count == 1 ? " was" : " were") + " still on " + _labelB + " " +
                   sw.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) +
                   "s after the delete on A - the removal did not come through";
        }

        /// <summary>An object goes before the ones it refers to; otherwise the newest goes first.</summary>
        private List<string> ReferrersFirst(List<string> ids) {
            var pending = new List<string>(ids);
            var ordered = new List<string>();
            while (pending.Count > 0) {
                var next = pending.FindLastIndex(id => !pending.Exists(other => IsReferenceTo(other, id)));
                if (next < 0) next = pending.Count - 1;     // references in a circle: any order is as good
                ordered.Add(pending[next]);
                pending.RemoveAt(next);
            }
            return ordered;
        }

        private bool IsReferenceTo(string id, string target) {
            HashSet<string> targets;
            return _targets.TryGetValue(id, out targets) && targets.Contains(target);
        }
    }
}

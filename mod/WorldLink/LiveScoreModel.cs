using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WorldLink
{
    public sealed class LiveScoreSample
    {
        public int Slot;
        public string Name;
        public decimal Achievement;
        public int Rank;
        public bool Connected;
    }

    // Track-scoped view state. Values are copied exactly, never interpolated or
    // forced to increase. The game remains the sole source of achievements/ranks.
    public sealed class LiveScoreModel
    {
        public bool Active { get; private set; }
        private readonly LiveScoreSample[] pending = new LiveScoreSample[4];
        private readonly string[] rawNames = new string[4];
        private readonly string[] cleanNames = new string[4];
        public LiveScoreSample[] Rows { get; private set; } = new LiveScoreSample[0];

        public void BeginTrack(bool partyPlay)
        {
            Rows = new LiveScoreSample[0];
            Active = partyPlay;
        }

        public void EndTrack()
        {
            Active = false;
            Rows = new LiveScoreSample[0];
        }

        public void Publish(IEnumerable<LiveScoreSample> samples)
        {
            if (!Active) return;
            Array.Clear(pending, 0, pending.Length);
            int count = 0;
            if (samples != null) foreach (var sample in samples)
            {
                if (sample == null || !(sample.Slot == 0 || sample.Slot >= 2 && sample.Slot <= 4)) continue;
                int index = sample.Slot == 0 ? 0 : sample.Slot - 1;
                if (pending[index] != null) throw new ArgumentException("Duplicate live-score player slot");
                pending[index] = sample; count++;
            }
            bool changed = Rows.Length != count;
            int rowIndex = 0;
            for (int i = 0; i < pending.Length; i++)
            {
                var sample = pending[i]; if (sample == null) continue;
                if (cleanNames[i] == null || rawNames[i] != sample.Name)
                { rawNames[i] = sample.Name; cleanNames[i] = CleanName(sample.Name); }
                var old = rowIndex < Rows.Length ? Rows[rowIndex] : null;
                changed |= old == null || old.Slot != sample.Slot || old.Name != cleanNames[i]
                    || old.Achievement != sample.Achievement || old.Rank != sample.Rank || old.Connected != sample.Connected;
                rowIndex++;
            }
            if (!changed) return;
            var next = new LiveScoreSample[count]; rowIndex = 0;
            for (int i = 0; i < pending.Length; i++)
            {
                var sample = pending[i]; if (sample == null) continue;
                next[rowIndex++] = new LiveScoreSample { Slot = sample.Slot, Name = cleanNames[i],
                    Achievement = sample.Achievement, Rank = sample.Rank, Connected = sample.Connected };
            }
            Rows = next;
        }

        public static string FormatAchievement(decimal value)
        {
            return value.ToString("0.0000", CultureInfo.InvariantCulture) + "%";
        }

        public static string FormatRank(int rank)
        {
            switch (rank) { case 1: return "1st"; case 2: return "2nd"; case 3: return "3rd"; case 4: return "4th"; default: return "--"; }
        }

        private static string CleanName(string name)
        {
            string result = new string((name ?? "").Where(character => !char.IsControl(character)).Take(32).ToArray());
            return result.Length == 0 ? "PLAYER" : result;
        }
    }
}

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
            var rows = (samples ?? Enumerable.Empty<LiveScoreSample>())
                .Where(sample => sample != null && (sample.Slot == 0 || sample.Slot >= 2 && sample.Slot <= 4))
                .OrderBy(sample => sample.Slot).ToArray();
            if (rows.Select(sample => sample.Slot).Distinct().Count() != rows.Length)
                throw new ArgumentException("Duplicate live-score player slot");
            Rows = rows.Select(sample => new LiveScoreSample { Slot = sample.Slot, Name = CleanName(sample.Name),
                Achievement = sample.Achievement, Rank = sample.Rank, Connected = sample.Connected }).ToArray();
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

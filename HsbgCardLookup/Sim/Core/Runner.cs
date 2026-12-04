using System;
using System.Diagnostics;
using System.Threading;

namespace HsbgCardLookup.Sim
{
    /// <summary>What many runs of one fight came to, from side 0's point of view.</summary>
    public sealed class SimResult
    {
        public int Runs, Wins, Ties, Losses, Stopped;
        public long DamageDealt, DamageTaken;   // sums over the runs won / lost
        public int LethalDealt, LethalTaken;     // runs whose damage reaches the other hero's health
        public int MaxAttacks; public long SumAttacks;
        public double Ms;
        public double Win => Runs == 0 ? 0 : (double)Wins / Runs;
        public double Tie => Runs == 0 ? 0 : (double)Ties / Runs;
        public double Loss => Runs == 0 ? 0 : (double)Losses / Runs;
        public double AvgDealt => Wins == 0 ? 0 : (double)DamageDealt / Wins;
        public double AvgTaken => Losses == 0 ? 0 : (double)DamageTaken / Losses;

        internal void Add(SimResult o)
        {
            Runs += o.Runs; Wins += o.Wins; Ties += o.Ties; Losses += o.Losses; Stopped += o.Stopped;
            DamageDealt += o.DamageDealt; DamageTaken += o.DamageTaken; LethalDealt += o.LethalDealt; LethalTaken += o.LethalTaken;
            MaxAttacks = Math.Max(MaxAttacks, o.MaxAttacks); SumAttacks += o.SumAttacks;
        }
    }

    /// <summary>Runs one fight many times on a few threads, within a cap on runs and a time budget.</summary>
    public static class Runner
    {
        public static SimResult Run(SimInput input, SimData data, int maxRuns = 10000, int threads = 2, int budgetMs = 500, ulong seed = 1)
        {
            var sw = Stopwatch.StartNew();
            var total = new SimResult();
            threads = Math.Max(1, Math.Min(threads, maxRuns));
            var parts = new SimResult[threads];
            int per = maxRuns / threads, extra = maxRuns % threads;
            Exception error = null;
            ThreadStart Work(int t) => () =>
            {
                try
                {
                    var f = new Fight(input, data, seed * 0x9E3779B97F4A7C15UL + (ulong)(t + 1) * 0xD1B54A32D192ED03UL);
                    var r = new SimResult();
                    int runs = per + (t < extra ? 1 : 0);
                    int ourHp = input.Sides[0].HeroHealth, theirHp = input.Sides[1].HeroHealth;
                    for (int i = 0; i < runs; i++)
                    {
                        if ((i & 255) == 255 && sw.ElapsedMilliseconds > budgetMs) break;
                        var o = f.Run();
                        r.Runs++;
                        if (o.Stopped) r.Stopped++;
                        r.SumAttacks += o.Attacks; if (o.Attacks > r.MaxAttacks) r.MaxAttacks = o.Attacks;
                        if (o.Result > 0) { r.Wins++; r.DamageDealt += o.Damage; if (theirHp > 0 && o.Damage >= theirHp) r.LethalDealt++; }
                        else if (o.Result < 0) { r.Losses++; r.DamageTaken += o.Damage; if (ourHp > 0 && o.Damage >= ourHp) r.LethalTaken++; }
                        else r.Ties++;
                    }
                    parts[t] = r;
                }
                catch (Exception e) { error = e; }
            };
            if (threads == 1) Work(0)();
            else
            {
                var ts = new Thread[threads];
                for (int t = 0; t < threads; t++) { ts[t] = new Thread(Work(t)) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; ts[t].Start(); }
                foreach (var th in ts) th.Join();
            }
            if (error != null) throw new InvalidOperationException("simulation failed: " + error.Message, error);
            foreach (var p in parts) if (p != null) total.Add(p);
            total.Ms = sw.Elapsed.TotalMilliseconds;
            return total;
        }
    }
}

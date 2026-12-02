using System;
using System.Collections.Generic;

namespace HsbgCardLookup.Sim
{
    /// <summary>One side as a fight starts.</summary>
    public sealed class SimSide
    {
        public readonly List<Minion> Board = new List<Minion>();
        public int HeroTier;
        /// <summary>Health plus armor, for the lethal chance; 0 = unknown.</summary>
        public int HeroHealth;
    }

    /// <summary>A fight to simulate: both sides (0 = ours), the card table, the damage cap.</summary>
    public sealed class SimInput
    {
        public readonly SimSide[] Sides = { new SimSide(), new SimSide() };
        public readonly List<SimCard> Cards = new List<SimCard>();
        /// <summary>The most damage a hero takes from one fight; 0 = no cap.</summary>
        public int DamageCap;
        /// <summary>Cards in the fight the engine does not act on yet (their names): the odds are approximate.</summary>
        public readonly List<string> Unmodelled = new List<string>();
        public bool Approximate => Unmodelled.Count > 0;
    }

    /// <summary>How one run of a fight ended, from side 0's point of view.</summary>
    public struct FightOutcome
    {
        public int Result;      // 1 side 0 won, 0 tie, -1 side 0 lost
        public int Damage;      // dealt to the losing hero
        public bool Stopped;    // ran past the attack limit
    }

    /// <summary>
    /// Plays one fight between two boards, once per <see cref="Run"/>. Knows the fight's shared rules:
    /// who attacks first and next, how a target is picked, damage both ways, deaths and what fills their
    /// places, the hero damage. Everything a keyword or a card adds goes through the rule hooks.
    /// </summary>
    public sealed class Fight
    {
        public readonly SimCard[] Cards;
        public readonly SimData Data;
        private readonly SimInput _input;
        private readonly Minion[][] _start = new Minion[2][];
        private readonly Minion[][] _b = new Minion[2][];
        private readonly int[] _n = new int[2];
        private readonly Rng _rng;
        private int _uid, _attacksMade;
        private readonly KeywordRegistry _kw;
        private readonly ulong _shieldBit;

        public Fight(SimInput input, SimData data, ulong seed)
        {
            _input = input; Data = data; _kw = data.Keywords; _shieldBit = _kw.Bit("divineShield");
            Cards = input.Cards.ToArray();
            _rng = new Rng(seed);
            int cap = data.Rules.BoardSize;
            for (int s = 0; s < 2; s++)
            {
                _start[s] = input.Sides[s].Board.ToArray();
                _b[s] = new Minion[cap];
            }
        }

        public Rng Random => _rng;
        /// <summary>Attacks made in the last run (tests).</summary>
        public int AttacksLastRun { get; private set; }
        public Minion[] Board(int side) => _b[side];
        public int Count(int side) => _n[side];

        /// <summary>Board indices of a side's living minions that carry <paramref name="bit"/>.</summary>
        public int MaskWith(int side, ulong bit)
        {
            int m = 0; var b = _b[side];
            for (int i = 0; i < _n[side]; i++) if ((b[i].Keywords & bit) != 0 && !b[i].Dead) m |= 1 << i;
            return m;
        }

        /// <summary>A fresh minion as its card is printed.</summary>
        public Minion FromCard(int card, int tier)
        {
            var c = Cards[card];
            return new Minion
            {
                Uid = ++_uid, Card = card, Attack = c.Attack, Health = c.Health, Tier = tier > 0 ? tier : c.Tier,
                Keywords = c.Keywords, Shields = (c.Keywords & _shieldBit) != 0 ? 1 : 0,
            };
        }

        /// <summary>Puts a minion on a side at <paramref name="pos"/>; false when the board is full.</summary>
        public bool Summon(int side, int pos, Minion m)
        {
            var b = _b[side]; int n = _n[side];
            if (n >= b.Length) return false;
            if (pos < 0) pos = 0; if (pos > n) pos = n;
            Array.Copy(b, pos, b, pos + 1, n - pos);
            if (m.Uid == 0) m.Uid = ++_uid;
            b[pos] = m; _n[side] = n + 1;
            return true;
        }

        /// <summary>A minion lost a Divine Shield (for cards that care, phase 2).</summary>
        public void ShieldLost(int side, ref Minion m) { }

        /// <summary>Sets the boards up as the fight starts, without playing it (tests of targeting).</summary>
        public void Reset()
        {
            for (int s = 0; s < 2; s++)
            {
                _n[s] = Math.Min(_start[s].Length, _b[s].Length);
                Array.Copy(_start[s], _b[s], _n[s]);
            }
        }

        public FightOutcome Run()
        {
            for (int s = 0; s < 2; s++)
            {
                _n[s] = Math.Min(_start[s].Length, _b[s].Length);
                Array.Copy(_start[s], _b[s], _n[s]);
            }
            _uid = 0; _attacksMade = 0;
            for (int s = 0; s < 2; s++) for (int i = 0; i < _n[s]; i++) _b[s][i].Uid = ++_uid;

            var outcome = new FightOutcome();
            int side = _n[0] > _n[1] ? 0 : _n[1] > _n[0] ? 1 : _rng.Next(2);
            int attacks = 0;
            while (_n[0] > 0 && _n[1] > 0)
            {
                if (++attacks > Data.Rules.MaxAttacks) { outcome.Stopped = true; break; }
                int a = NextAttacker(side);
                if (a < 0)
                {
                    if (NextAttacker(1 - side) < 0) break;      // neither side can attack: a tie
                    side = 1 - side;
                    continue;
                }
                Turn(side, a);
                side = 1 - side;
            }
            AttacksLastRun = _attacksMade;

            if (_n[0] > 0 && _n[1] == 0) { outcome.Result = 1; outcome.Damage = HeroDamage(0); }
            else if (_n[1] > 0 && _n[0] == 0) { outcome.Result = -1; outcome.Damage = HeroDamage(1); }
            return outcome;
        }

        // The winner's tavern tier plus its surviving minions' tiers, up to the cap.
        private int HeroDamage(int winner)
        {
            int d = _input.Sides[winner].HeroTier;
            for (int i = 0; i < _n[winner]; i++) d += _b[winner][i].Tier;
            return _input.DamageCap > 0 ? Math.Min(d, _input.DamageCap) : d;
        }

        // The left-most minion the cursor has not passed that can attack; when every one is passed, a new cycle.
        private int NextAttacker(int side)
        {
            var b = _b[side]; int n = _n[side];
            for (int i = 0; i < n; i++) if (!b[i].Passed && b[i].Attack > 0) return i;
            bool any = false;
            for (int i = 0; i < n; i++) if (b[i].Attack > 0) { any = true; break; }
            if (!any) return -1;
            for (int i = 0; i < n; i++) b[i].Passed = false;
            for (int i = 0; i < n; i++) if (b[i].Attack > 0) return i;
            return -1;
        }

        private int IndexOf(int side, int uid)
        {
            var b = _b[side];
            for (int i = 0; i < _n[side]; i++) if (b[i].Uid == uid) return i;
            return -1;
        }

        // One minion's turn: as many attacks as its keywords give, while it lives and has targets.
        private void Turn(int side, int index)
        {
            int uid = _b[side][index].Uid;
            _b[side][index].Passed = true;
            int count = 1;
            foreach (var r in _kw.Counting) if (_b[side][index].Has(r.Bit) && r.Attacks > count) count = r.Attacks;
            for (int k = 0; k < count; k++)
            {
                int i = IndexOf(side, uid);
                if (i < 0 || _b[side][i].Attack <= 0 || _n[1 - side] == 0) break;
                int t = PickTarget(1 - side);
                if (t < 0) break;
                Attack(side, i, 1 - side, t);
                _attacksMade++;
                ResolveDeaths(side);
            }
        }

        /// <summary>The defender an attack on <paramref name="side"/> picks now (public for tests).</summary>
        public int PickTarget(int side)
        {
            int mask = (1 << _n[side]) - 1;
            foreach (var r in _kw.Targeting) mask = r.FilterTargets(this, side, mask);
            if (mask == 0) return -1;
            int count = 0;
            for (int m = mask; m != 0; m &= m - 1) count++;
            int pick = _rng.Next(count);
            for (int i = 0; i < _n[side]; i++)
                if ((mask & (1 << i)) != 0 && pick-- == 0) return i;
            return -1;
        }

        private void Attack(int s, int i, int d, int t)
        {
            foreach (var r in _kw.Attacking) if (_b[s][i].Has(r.Bit)) r.OnAttack(this, ref _b[s][i]);
            var toDefender = new Damage { Amount = _b[s][i].Attack, Defending = true, SourceSide = s, SourceIndex = i };
            var toAttacker = new Damage { Amount = _b[d][t].Attack, Defending = false, SourceSide = d, SourceIndex = t };
            int dealtToDefender = Hit(d, t, toDefender);
            int dealtToAttacker = Hit(s, i, toAttacker);
            foreach (var r in _kw.Dealing)
            {
                if (_b[s][i].Has(r.Bit)) r.AfterDealing(this, s, i, d, t, dealtToDefender);
                if (_b[d][t].Has(r.Bit)) r.AfterDealing(this, d, t, s, i, dealtToAttacker);
            }
        }

        /// <summary>Damage to one minion through the rules of its keywords; returns what was dealt.</summary>
        public int Hit(int side, int index, Damage dmg)
        {
            foreach (var r in _kw.Damaging) if (_b[side][index].Has(r.Bit)) r.BeforeDamage(this, side, ref _b[side][index], ref dmg);
            if (dmg.Amount <= 0) return 0;
            _b[side][index].Health -= dmg.Amount;
            return dmg.Amount;
        }

        private struct Death { public int Side, Slot; public Minion M; }
        private readonly List<Death> _deaths = new List<Death>(14);

        // Removes the dead, the active side's first, and lets their rules fill their places, left to right.
        // A death's place is counted in survivors before it, so the summons of several land where each was.
        private void ResolveDeaths(int active)
        {
            for (int round = 0; round < 32; round++)
            {
                _deaths.Clear();
                for (int k = 0; k < 2; k++)
                {
                    int s = k == 0 ? active : 1 - active;
                    var b = _b[s]; int keep = 0;
                    for (int i = 0; i < _n[s]; i++)
                    {
                        if (b[i].Dead) _deaths.Add(new Death { Side = s, Slot = keep, M = b[i] });
                        else b[keep++] = b[i];
                    }
                    _n[s] = keep;
                }
                if (_deaths.Count == 0) return;
                int shiftSide = -1, shift = 0;
                foreach (var death in _deaths)
                {
                    if (death.Side != shiftSide) { shiftSide = death.Side; shift = 0; }
                    int pos = death.Slot + shift, start = pos;
                    var dead = death.M;
                    foreach (var r in _kw.Dying) if (dead.Has(r.Bit)) r.OnDeath(this, death.Side, ref dead, ref pos);
                    shift += pos - start;
                }
            }
        }
    }

    /// <summary>xorshift64*: small, fast, seedable, one per thread.</summary>
    public sealed class Rng
    {
        private ulong _s;
        public Rng(ulong seed) { _s = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }
        public ulong NextU()
        {
            _s ^= _s >> 12; _s ^= _s << 25; _s ^= _s >> 27;
            return _s * 0x2545F4914F6CDD1DUL;
        }
        /// <summary>0 ≤ value &lt; n.</summary>
        public int Next(int n) => (int)((NextU() >> 33) % (ulong)n);
    }
}

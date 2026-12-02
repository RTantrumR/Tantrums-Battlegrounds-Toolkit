using System;
using System.Collections.Generic;
using HsbgCardLookup.Sim.Effects;

namespace HsbgCardLookup.Sim
{
    /// <summary>A side's numbers that effects read and change during a fight.</summary>
    public sealed class PlayerState
    {
        public int SpellAtk, SpellHp;   // what the side's Tavern spells add (TAVERN_SPELL_*_INCREASE)
        public int GemAtk = 1, GemHp = 1;   // what one Blood Gem gives
        public int DeityCard = -1;      // card table index of the side's Deity; -1 = none
        public int DeityAtk, DeityHp;   // its stats when it wakes
        public int DeityCount;          // friendly Aberrations that must die before it wakes
        public uint DeityWakeTypes;     // the type whose deaths count (rules.json deity.wokenBy)
        public PlayerState Copy() => (PlayerState)MemberwiseClone();
    }

    /// <summary>One side as a fight starts.</summary>
    public sealed class SimSide
    {
        public readonly List<Minion> Board = new List<Minion>();
        public int HeroTier;
        /// <summary>Health plus armor, for the lethal chance; 0 = unknown.</summary>
        public int HeroHealth;
        public PlayerState Player = new PlayerState();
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
        /// <summary>Minion type bits that exist (the "All" type is all of them).</summary>
        public uint[] TypeBits = new uint[0];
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
    /// places, the hero damage. Everything a keyword or a card adds goes through the rule hooks and the
    /// card definitions (Effects/).
    /// </summary>
    public sealed class Fight
    {
        public readonly SimCard[] Cards;
        public readonly SimData Data;
        public readonly uint[] TypeBits;
        private readonly SimInput _input;
        private readonly Minion[][] _start = new Minion[2][];
        private readonly Minion[][] _b = new Minion[2][];
        private readonly int[] _n = new int[2];
        private readonly PlayerState[] _player = new PlayerState[2];
        private readonly Rng _rng;
        private int _uid, _attacksMade;
        private readonly KeywordRegistry _kw;
        private readonly ulong _shieldBit, _bonusBits;
        private readonly ulong[] _bonusList;
        private int _depth;             // effect nesting guard

        public Fight(SimInput input, SimData data, ulong seed)
        {
            _input = input; Data = data; _kw = data.Keywords; _shieldBit = _kw.Bit("divineShield");
            _bonusList = _kw.BonusBits.ToArray();
            foreach (var b in _bonusList) _bonusBits |= b;
            Cards = input.Cards.ToArray();
            TypeBits = input.TypeBits;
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
        public PlayerState Player(int side) => _player[side];

        /// <summary>Board indices of a side's living minions that carry <paramref name="bit"/>.</summary>
        public int MaskWith(int side, ulong bit)
        {
            int m = 0; var b = _b[side];
            for (int i = 0; i < _n[side]; i++) if ((b[i].Keywords & bit) != 0 && !b[i].Dead) m |= 1 << i;
            return m;
        }

        public int IndexOf(int side, int uid)
        {
            var b = _b[side];
            for (int i = 0; i < _n[side]; i++) if (b[i].Uid == uid) return i;
            return -1;
        }

        public Minion? Get(MinionRef r) { int i = IndexOf(r.Side, r.Uid); return i < 0 ? (Minion?)null : _b[r.Side][i]; }

        /// <summary>How many minion types a side's living minions cover; an All-type minion fills one missing type.</summary>
        public int TypesOn(int side)
        {
            uint have = 0; int all = 0, all1 = 0; var b = _b[side];
            foreach (uint bit in TypeBits) all1++;
            for (int i = 0; i < _n[side]; i++)
            {
                if (b[i].Dead) continue;
                uint t = Cards[b[i].Card].Types;
                if (Cards[b[i].Card].AllTypes) all++; else have |= t;
            }
            int n = 0; foreach (uint bit in TypeBits) if ((have & bit) != 0) n++;
            return Math.Min(all1, n + all);
        }

        public bool HasDeathrattle(int side, ref Minion m) =>
            m.DeathrattleTag || (Cards[m.Card].Def != null && Cards[m.Card].Def.Has(Trigger.Deathrattle));

        /// <summary>A fresh minion as its card is printed.</summary>
        public Minion FromCard(int card, int tier)
        {
            var c = Cards[card];
            return new Minion
            {
                Card = card, Attack = c.Attack, Health = c.Health, Tier = tier > 0 ? tier : c.Tier,
                Keywords = c.Keywords, Shields = (c.Keywords & _shieldBit) != 0 ? 1 : 0, Sd1 = c.Sd1, Sd2 = c.Sd2,
            };
        }

        // ── changes effects make ────────────────────────────────────────────────────────────

        public void Buff(MinionRef r, int atk, int hp)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            _b[r.Side][i].Attack = Math.Max(0, _b[r.Side][i].Attack + atk);
            _b[r.Side][i].Health += hp;
        }

        public void GiveKeyword(MinionRef r, ulong bit)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            _b[r.Side][i].Keywords |= bit;
            if ((bit & _shieldBit) != 0 && _b[r.Side][i].Shields == 0) _b[r.Side][i].Shields = 1;
        }

        public void GiveRandomBonusKeyword(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            int n = 0; foreach (var b in _bonusList) if ((_b[r.Side][i].Keywords & b) == 0) n++;
            if (n == 0) return;
            int pick = _rng.Next(n);
            foreach (var b in _bonusList) if ((_b[r.Side][i].Keywords & b) == 0 && pick-- == 0) { GiveKeyword(r, b); return; }
        }

        public void RemoveBonusKeywords(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            _b[r.Side][i].Keywords &= ~_bonusBits;
            if ((_bonusBits & _shieldBit) != 0) _b[r.Side][i].Shields = 0;
        }

        public void BuffDeity(int side, int atk, int hp)
        {
            var p = _player[side];
            if (p.DeityCard < 0) return;
            p.DeityAtk += atk; p.DeityHp += hp;
            for (int i = 0; i < _n[side]; i++) if (_b[side][i].Card == p.DeityCard && !_b[side][i].Dead) { _b[side][i].Attack += atk; _b[side][i].Health += hp; }
        }

        public void Destroy(MinionRef r) { int i = IndexOf(r.Side, r.Uid); if (i >= 0) _b[r.Side][i].Destroyed = true; }

        /// <summary>Damage from an effect (not an attack); the source is its killer, and its Poisonous counts.</summary>
        public void EffectDamage(EffectContext c, MinionRef r, int amount)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0 || amount <= 0) return;
            int si = c.SourceAlive ? IndexOf(c.Side, c.Source.Uid) : -1;
            int dealt = Hit(r.Side, i, new Damage { Amount = amount, Defending = false, SourceSide = c.Side, SourceIndex = si }, c.Source.Uid);
            if (si >= 0) foreach (var rule in _kw.Dealing) if (_b[c.Side][si].Has(rule.Bit)) rule.AfterDealing(this, c.Side, si, r.Side, i, dealt);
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

        /// <summary>A summon by an effect: in the dead source's place, else to the right of the source (after what
        /// it already summoned). Fires the side's "summoned" and "excess summon" watchers.</summary>
        public void SummonFor(EffectContext c, Minion m)
        {
            int pos;
            if (c.Slot >= 0) pos = c.Slot;
            else
            {
                int i = c.SourceAlive ? IndexOf(c.Side, c.Source.Uid) : -1;
                pos = i < 0 ? _n[c.Side] : i + 1 + c.Placed;
            }
            if (m.Uid == 0) m.Uid = ++_uid;
            m.Passed = c.Slot >= 0 ? c.Source.Passed : false;
            if (!Summon(c.Side, pos, m)) { Watch(c.Side, Trigger.ExcessSummon, new MinionRef(c.Side, m.Uid), -1, otherTypes: Cards[m.Card].Types); return; }
            if (c.Slot >= 0) c.Slot++; else c.Placed++;
            Watch(c.Side, Trigger.Summoned, new MinionRef(c.Side, m.Uid), m.Uid);
        }

        /// <summary>Runs a living minion's Deathrattles now ("trigger your left-most Deathrattle"); summons go to its right.</summary>
        public void TriggerDeathrattles(MinionRef r)
        {
            int i = IndexOf(r.Side, r.Uid); if (i < 0) return;
            var m = _b[r.Side][i];
            var def = Cards[m.Card].Def; if (def == null) return;
            // A Deathrattle made to trigger counts for Titus-type auras like one that fires on death (assumed).
            var c = new EffectContext { Side = r.Side, Source = m, SourceAlive = true, Times = DeathrattleRuns(r.Side) };
            foreach (var e in def.Effects) if (e.On == Trigger.Deathrattle) Run(e, c);
        }

        // ── running effects ─────────────────────────────────────────────────────────────────

        private void Run(Effect e, EffectContext c)
        {
            if (++_depth > 64) { _depth--; return; }
            int times = e.Times.Eval(this, c.Side, ref c.Source) * Math.Max(1, c.Times);
            for (int t = 0; t < times; t++)
                foreach (var a in e.Actions)
                {
                    if (c.SourceAlive) { var now = Get(new MinionRef(c.Side, c.Source.Uid)); if (now.HasValue) c.Source = now.Value; }
                    a.Run(this, c);
                }
            _depth--;
        }

        private void Fire(int side, int index, Trigger t, EffectContext c)
        {
            var def = Cards[_b[side][index].Card].Def;
            if (def == null) return;
            foreach (var e in def.Effects)
                if (e.On == t) Run(e, c);
        }

        /// <summary>The living minions of a side that watch for <paramref name="t"/> (a summon, an attack, a death).</summary>
        private void Watch(int side, Trigger t, MinionRef other, int exceptUid, bool otherHasRally = false, bool otherHasDeathrattle = false, uint otherTypes = 0)
        {
            if (other.Uid != 0 && otherTypes == 0) { var o = Get(other); if (o.HasValue) otherTypes = Cards[o.Value.Card].Types; }
            var uids = new List<int>();
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead && _b[side][i].Uid != exceptUid && Cards[_b[side][i].Card].Def != null) uids.Add(_b[side][i].Uid);
            foreach (int uid in uids)
            {
                int i = IndexOf(side, uid); if (i < 0) continue;
                var def = Cards[_b[side][i].Card].Def;
                foreach (var e in def.Effects)
                {
                    if (e.On != t) continue;
                    if (e.Types != 0 && (otherTypes & e.Types) == 0) continue;
                    if (e.NeedsRally && !otherHasRally) continue;
                    if (e.NeedsDeathrattle && !otherHasDeathrattle) continue;
                    i = IndexOf(side, uid); if (i < 0) break;
                    Run(e, new EffectContext { Side = side, Source = _b[side][i], SourceAlive = true, Other = other });
                }
            }
        }

        private int DeathrattleRuns(int side)
        {
            int runs = 1;
            for (int i = 0; i < _n[side]; i++)
            {
                if (_b[side][i].Dead) continue;
                var def = Cards[_b[side][i].Card].Def; if (def == null) continue;
                foreach (var a in def.Auras) if (a.Kind == Aura.DeathrattleExtra) runs += a.Amount.Eval(this, side, ref _b[side][i]);
            }
            return runs;
        }

        private bool HasAura(int side, int index, Aura kind)
        {
            var def = Cards[_b[side][index].Card].Def; if (def == null) return false;
            foreach (var a in def.Auras) if (a.Kind == kind) return true;
            return false;
        }

        // ── the fight ───────────────────────────────────────────────────────────────────────

        /// <summary>Sets the boards up as the fight starts, without playing it (tests of targeting).</summary>
        public void Reset()
        {
            for (int s = 0; s < 2; s++)
            {
                _n[s] = Math.Min(_start[s].Length, _b[s].Length);
                Array.Copy(_start[s], _b[s], _n[s]);
                _player[s] = _input.Sides[s].Player.Copy();
            }
            _uid = 0; _attacksMade = 0; _depth = 0;
            for (int s = 0; s < 2; s++) for (int i = 0; i < _n[s]; i++) _b[s][i].Uid = ++_uid;
        }

        public FightOutcome Run()
        {
            Reset();
            var outcome = new FightOutcome();
            StartOfCombat();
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

        // Start of Combat: the sides in random order (recorded fights show both orders), each left to right.
        private void StartOfCombat()
        {
            int first = _rng.Next(2);
            for (int k = 0; k < 2; k++)
            {
                int s = k == 0 ? first : 1 - first;
                var uids = new List<int>();
                for (int i = 0; i < _n[s]; i++) uids.Add(_b[s][i].Uid);
                foreach (int uid in uids)
                {
                    int i = IndexOf(s, uid);
                    if (i < 0 || _b[s][i].Dead) continue;
                    var def = Cards[_b[s][i].Card].Def;
                    if (def == null || !def.Has(Trigger.StartOfCombat)) continue;
                    Fire(s, i, Trigger.StartOfCombat, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true });
                    ResolveDeaths(s);
                }
            }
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
            int mask = 0;
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead) mask |= 1 << i;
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
            int au = _b[s][i].Uid, du = _b[d][t].Uid;
            var target = new MinionRef(d, du);
            // Before the damage: the attacker's Rally, its side's "whenever a friendly minion attacks", the defender's "is attacked".
            Fire(s, i, Trigger.Rally, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true, Target = target });
            i = IndexOf(s, au);
            if (i >= 0)
            {
                var def = Cards[_b[s][i].Card].Def;
                bool rally = _b[s][i].RallyTag || (def != null && def.Has(Trigger.Rally));
                Watch(s, Trigger.FriendlyAttacks, new MinionRef(s, au), au, otherHasRally: rally);
            }
            t = IndexOf(d, du);
            if (t >= 0) Fire(d, t, Trigger.Attacked, new EffectContext { Side = d, Source = _b[d][t], SourceAlive = true, Target = new MinionRef(s, au) });
            i = IndexOf(s, au); t = IndexOf(d, du);
            if (i < 0 || t < 0 || _b[s][i].Dead || _b[d][t].Dead) return;

            var toDefender = new Damage { Amount = _b[s][i].Attack, Defending = true, SourceSide = s, SourceIndex = i };
            var toAttacker = new Damage { Amount = _b[d][t].Attack, Defending = false, SourceSide = d, SourceIndex = t };
            bool defenderWasAlive = _b[d][t].Health > 0;
            int dealtToDefender = Hit(d, t, toDefender, au);
            int dealtToAttacker = Hit(s, i, toAttacker, du);
            if (HasAura(s, i, Aura.Cleave))
            {
                int atk = _b[s][i].Attack;
                if (t > 0) Hit(d, t - 1, new Damage { Amount = atk, SourceSide = s, SourceIndex = i }, au);
                if (t + 1 < _n[d]) Hit(d, t + 1, new Damage { Amount = atk, SourceSide = s, SourceIndex = i }, au);
            }
            foreach (var r in _kw.Dealing)
            {
                if (_b[s][i].Has(r.Bit)) r.AfterDealing(this, s, i, d, t, dealtToDefender);
                if (_b[d][t].Has(r.Bit)) r.AfterDealing(this, d, t, s, i, dealtToAttacker);
            }
            if (defenderWasAlive && _b[d][t].Health <= 0)
                Fire(s, i, Trigger.KillsByAttack, new EffectContext { Side = s, Source = _b[s][i], SourceAlive = true, Target = target, Excess = -_b[d][t].Health });
        }

        /// <summary>Damage to one minion through the rules of its keywords; returns what was dealt.</summary>
        public int Hit(int side, int index, Damage dmg, int sourceUid = 0)
        {
            foreach (var r in _kw.Damaging) if (_b[side][index].Has(r.Bit)) r.BeforeDamage(this, side, ref _b[side][index], ref dmg);
            if (dmg.Amount <= 0) return 0;
            bool alive = _b[side][index].Health > 0;
            _b[side][index].Health -= dmg.Amount;
            if (alive && _b[side][index].Health <= 0 && sourceUid != 0) _b[side][index].KilledBy = sourceUid;
            return dmg.Amount;
        }

        /// <summary>A minion lost a Divine Shield (for cards that care, later).</summary>
        public void ShieldLost(int side, ref Minion m) { }

        private struct Death { public int Side, Slot; public Minion M; }
        private readonly List<Death> _deaths = new List<Death>(14);

        // Removes the dead, the active side's first, and lets them act, left to right: Deathrattles (run once
        // more per Titus-type aura on their side), then keyword rules (Reborn), in the dead minion's place; then
        // the side's death watchers (Avenge, "whenever a friendly minion dies") and the Deity's countdown.
        private void ResolveDeaths(int active)
        {
            for (int round = 0; round < 32; round++)
            {
                var deaths = new List<Death>();
                for (int k = 0; k < 2; k++)
                {
                    int s = k == 0 ? active : 1 - active;
                    var b = _b[s]; int keep = 0;
                    for (int i = 0; i < _n[s]; i++)
                    {
                        if (b[i].Dead) deaths.Add(new Death { Side = s, Slot = keep, M = b[i] });
                        else b[keep++] = b[i];
                    }
                    _n[s] = keep;
                }
                if (deaths.Count == 0) return;
                int shiftSide = -1, shift = 0;
                foreach (var death in deaths)
                {
                    if (death.Side != shiftSide) { shiftSide = death.Side; shift = 0; }
                    int pos = death.Slot + shift, start = pos;
                    var dead = death.M;
                    var def = Cards[dead.Card].Def;
                    if (def != null && def.Has(Trigger.Deathrattle))
                    {
                        var c = new EffectContext { Side = death.Side, Source = dead, SourceAlive = false, Slot = pos, Times = DeathrattleRuns(death.Side) };
                        foreach (var e in def.Effects) if (e.On == Trigger.Deathrattle) Run(e, c);
                        pos = c.Slot;
                    }
                    foreach (var r in _kw.Dying) if (dead.Has(r.Bit)) r.OnDeath(this, death.Side, ref dead, ref pos);
                    // The Deity: woken by the death of a friendly Aberration (not a Deity), in that minion's place.
                    var p = _player[death.Side];
                    if (p.DeityCard >= 0 && p.DeityCount > 0 && (Cards[dead.Card].Types & p.DeityWakeTypes) != 0 && dead.Card != p.DeityCard)
                    {
                        if (--p.DeityCount == 0)
                        {
                            var god = FromCard(p.DeityCard, 0); god.Attack = p.DeityAtk; god.Health = p.DeityHp; god.Passed = dead.Passed;
                            god.Uid = ++_uid;
                            if (Summon(death.Side, pos, god)) pos++;
                        }
                    }
                    shift += pos - start;
                    var deadRef = new MinionRef(death.Side, dead.Uid);
                    bool dr = dead.DeathrattleTag || (def != null && def.Has(Trigger.Deathrattle));
                    Watch(death.Side, Trigger.FriendlyDies, deadRef, dead.Uid, otherHasDeathrattle: dr, otherTypes: Cards[dead.Card].Types);
                    Avenge(death.Side);
                }
            }
        }

        // Every living minion with Avenge on that side counts the death; at its count it fires and starts again.
        private void Avenge(int side)
        {
            var uids = new List<int>();
            for (int i = 0; i < _n[side]; i++) if (!_b[side][i].Dead && Cards[_b[side][i].Card].Def != null && Cards[_b[side][i].Card].Def.Has(Trigger.Avenge)) uids.Add(_b[side][i].Uid);
            foreach (int uid in uids)
            {
                int i = IndexOf(side, uid); if (i < 0) continue;
                foreach (var e in Cards[_b[side][i].Card].Def.Effects)
                {
                    if (e.On != Trigger.Avenge) continue;
                    i = IndexOf(side, uid); if (i < 0) break;
                    if (++_b[side][i].AvengeCount < e.Count) continue;
                    _b[side][i].AvengeCount = 0;
                    Run(e, new EffectContext { Side = side, Source = _b[side][i], SourceAlive = true });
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

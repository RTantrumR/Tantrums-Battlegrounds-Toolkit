namespace HsbgCardLookup.Sim
{
    /// <summary>What the card data says about a card, as a fight needs it (reborn and summons start from this).</summary>
    public sealed class SimCard
    {
        public string Id;
        public string Name;
        public int Attack, Health, Tier;
        public ulong Keywords;          // the card's own keywords, as bits of the keyword registry
        public bool Golden;
        public int GoldenTwin = -1;     // index of its golden card, filled when a board holds a card that makes minions golden
        public int PlainTwin = -1;      // index of a golden card's normal one, filled when a card of the fight gives plain copies
        /// <summary>The card has text the engine does not act on yet: a fight it is in is approximate.</summary>
        public bool Unmodelled;
        public uint Types;              // minion type bits (SimInput.TypeBits)
        public bool AllTypes;           // the "All" type: counts as every type, but fills one in "your minion types"
        public int Sd1, Sd2;            // script data a fresh copy starts with (a token's own)
        public Effects.CardDef Def;     // compiled definition; null = none (keywords only, shop-only, or unknown)
        public bool IsDeity;            // a Deity card (rules.json deity.mark in its text)
        public bool IsMinion = true;    // a minion card (a hand can hold others that act: a Lockbox)
        /// <summary>The card is a Battlecry / Deathrattle / Rally minion, whether or not what it does matters in a fight:
        /// it counts for "trigger a Battlecry", "a friendly Rally minion". A minion on the board goes by its own tags.</summary>
        public bool HasBattlecry, HasDeathrattle, HasRally;
        public bool CountsDeaths;       // rules.json gameDeaths: its "this game" count is of the copies that died
        public bool IsSecret;           // a Secret ("Secret: When ..."): among a side's others it goes off once; a hero power's trigger runs every time
        public SimCard Clone() => (SimCard)MemberwiseClone();
        public bool GameScript;         // its script data counts something game-wide ("Improved by each card you've discarded this game"): a Reborn copy keeps it
    }

    /// <summary>One minion during a fight. A struct: a board is an array of these, copied whole for every run, so its fields
    /// are packed.</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
    public struct Minion
    {
        public int Uid;                 // unique within one fight run
        public int Card;                // index into Fight.Cards
        public int Attack, Health;
        public int Tier;                // tavern tier, for the hero damage
        public ulong Keywords;          // bits of the keyword registry
        public int Shields;             // Divine Shield charges
        public bool Destroyed;          // killed outright (poison), whatever its health
        public int Sd1, Sd2;            // TAG_SCRIPT_DATA_NUM_1/2: the live numbers its text shows
        public int AvengeCount;         // friendly deaths counted towards its Avenge
        public int KilledBy;            // uid of the minion whose damage or poison killed it, negative when that one is on its own side
        public bool DeathrattleTag, RallyTag, BattlecryTag;   // has a Deathrattle / Rally / Battlecry (given by an enchantment too)
        public int MaxHealth;           // the most Health it has had (buffs raise it; damage doesn't lower it)
        public int EntryAtk, EntryHp;   // a fresh minion's "this game" type bonus, not yet counted as stats it gained
        public bool Left;               // it has left play: LeftAtk/LeftHp = what its side's "this game" bonuses had given it by then
        public int LeftAtk, LeftHp;
        public int SpellAtk, SpellHp;   // what an enchantment on it adds to its side's Tavern spells while it lives (a magnetized Enchanted Sentinel)
        public int KeepAtk, KeepHp;     // its own "has +X/+Y for each ... this game (wherever this is)": a Reborn copy has it too
        public int Uses;                // runs of its limited effects this combat
        /// <summary>Effects granted to it: card table index + 1 of the granting definition; negative = only its Deathrattle.</summary>
        public int G1, G2, G3;
        public byte N1, N2, N3;         // how many times in a row each granted definition is there (three Unholy Rituals: one slot, 3)
        /// <summary>The granted definitions after the third: 1 + the place in the fight's list of { code, count, code, count ... }
        /// (an index, as a reference in this struct made every fight a fifth slower). An entry is never changed: copies share it.</summary>
        public int More;

        /// <summary>One more granted definition, in the order they came (a Fish of N'Zoth's Deathrattles ran in the order it
        /// got them, 8 Nov log1953093261 round 12): the last one again counts up its slot.</summary>
        public void AddGrant(int code, System.Collections.Generic.List<int[]> list)
        {
            if (G1 == 0 || (G2 == 0 && G1 == code && N1 < byte.MaxValue)) { G1 = code; N1++; }
            else if (G2 == 0 || (G3 == 0 && G2 == code && N2 < byte.MaxValue)) { G2 = code; N2++; }
            else if (G3 == 0 || (More == 0 && G3 == code && N3 < byte.MaxValue)) { G3 = code; N3++; }
            else
            {
                var old = More == 0 ? new int[0] : list[More - 1];
                int n = old.Length;
                bool again = n > 0 && old[n - 2] == code;
                var more = new int[again ? n : n + 2];
                System.Array.Copy(old, more, n);
                if (again) more[n - 1]++; else { more[n] = code; more[n + 1] = 1; }
                list.Add(more); More = list.Count;
            }
        }
        public void TakeGrants(ref Minion from) { G1 = from.G1; G2 = from.G2; G3 = from.G3; N1 = from.N1; N2 = from.N2; N3 = from.N3; More = from.More; }
        public bool FullReborn;         // its Reborn brings it back with full Health and enchantments, keywords it has lost included (Timewarped Hag, Persisting Horror)
        public bool Dead => Health <= 0 || Destroyed;
        public bool Has(ulong bit) => (Keywords & bit) != 0;
    }

    /// <summary>One hit about to land on a minion; rules may change the amount before it is applied.</summary>
    public struct Damage
    {
        public int Amount;
        /// <summary>The minion takes this as the target of an attack (not as the attacker hitting back).</summary>
        public bool Defending;
        public int SourceSide, SourceIndex;
    }
}

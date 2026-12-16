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
        /// <summary>The card has text the engine does not act on yet: a fight it is in is approximate.</summary>
        public bool Unmodelled;
        public uint Types;              // minion type bits (SimInput.TypeBits)
        public bool AllTypes;           // the "All" type: counts as every type, but fills one in "your minion types"
        public int Sd1, Sd2;            // script data a fresh copy starts with (a token's own)
        public Effects.CardDef Def;     // compiled definition; null = none (keywords only, shop-only, or unknown)
        public bool IsDeity;            // a Deity card (rules.json deity.mark in its text)
        /// <summary>The card is a Battlecry / Deathrattle / Rally minion, whether or not what it does matters in a fight:
        /// it counts for "trigger a Battlecry", "a friendly Rally minion". A minion on the board goes by its own tags.</summary>
        public bool HasBattlecry, HasDeathrattle, HasRally;
        public bool CountsDeaths;       // rules.json gameDeaths: its "this game" count is of the copies that died
        public bool GameScript;         // its script data counts something game-wide ("Improved by each card you've discarded this game"): a Reborn copy keeps it
    }

    /// <summary>One minion during a fight. A struct: a board is an array of these, copied whole for every run.</summary>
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
        public int KilledBy;            // uid of the minion whose damage killed it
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
        public byte N1, N2, N3;         // how many times each granted definition is there (three Unholy Rituals: one slot, 3)

        /// <summary>One more granted definition: the same one again counts up its slot; false when three different
        /// ones are already there.</summary>
        public bool AddGrant(int code)
        {
            if (G1 == code) { N1++; return true; }
            if (G2 == code) { N2++; return true; }
            if (G3 == code) { N3++; return true; }
            if (G1 == 0) { G1 = code; N1 = 1; return true; }
            if (G2 == 0) { G2 = code; N2 = 1; return true; }
            if (G3 == 0) { G3 = code; N3 = 1; return true; }
            return false;
        }
        public bool FullReborn;         // its Reborn brings it back with full Health and enchantments (Timewarped Hag)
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

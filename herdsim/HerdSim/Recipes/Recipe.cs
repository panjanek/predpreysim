using System.Text.Json.Nodes;

namespace HerdSim.Recipes;

public enum Edges { Wrap, Walls }
public enum BrainKind { Neural, Rules }
public enum Grouping { Unrelated, Families, Clones }
public enum Cooperation { None, Helpers, Flanking }
public enum HidingMode { None, Anywhere, Refuges }
/// <summary>Which prey inherit their looks.</summary>
public enum Looks { None, Poisonous, Harmless, Both }
public enum EvolutionMode { Generational, Continuous }

/// <summary>Everything that defines an experiment. Loaded from a recipe JSON file; every value here is the default.</summary>
public sealed class Recipe
{
    public string Name { get; set; } = "unnamed";
    public string Description { get; set; } = "";
    public int Seed { get; set; } = 1;
    public WorldRecipe World { get; set; } = new();
    public RockRecipe Rocks { get; set; } = new();
    public FoodRecipe Food { get; set; } = new();
    public HungerRecipe Hunger { get; set; } = new();
    public HidingRecipe Hiding { get; set; } = new();
    public VigilanceRecipe Vigilance { get; set; } = new();
    public AttackRecipe Attack { get; set; } = new();
    public DefenceRecipe Defence { get; set; } = new();
    public SignalRecipe Signals { get; set; } = new();
    public ScentRecipe Scent { get; set; } = new();
    public SpeciesRecipe Prey { get; set; } = new();
    public SpeciesRecipe Predator { get; set; } = new()
    {
        Count = 3, Population = 64, Speed = 1.2f, MaxTurn = 0.25f, Vision = 80, NeighbourVision = 150, MoveCost = 0,
    };
    public EvolutionRecipe Evolution { get; set; } = new();
    public EcologyRecipe Ecology { get; set; } = new();
    public OutputRecipe Output { get; set; } = new();
    /// <summary>Settings that change at a given generation, e.g. a slower predator from generation 100 on.</summary>
    public List<ScheduleStep> Schedule { get; set; } = [];
}

public sealed class WorldRecipe
{
    /// <summary>Side of the square arena.</summary>
    public float Size { get; set; } = 400;
    public Edges Edges { get; set; } = Edges.Wrap;
    /// <summary>Steps per episode, or per epoch in continuous mode.</summary>
    public int Steps { get; set; } = 800;
}

/// <summary>Round rocks at random places, drawn anew for every world. Nobody can see, walk or grow through them; sounds and scents pass.</summary>
public sealed class RockRecipe
{
    public int Count { get; set; } = 0;
    public float Radius { get; set; } = 20;
    /// <summary>Distance from its surface at which creatures notice a rock.</summary>
    public float Sight { get; set; } = 60;
}

public sealed class FoodRecipe
{
    /// <summary>Energy every grazing prey gains per step, wherever it is. 0 turns the pasture off.</summary>
    public float PastureIncome { get; set; } = 0.01f;
    /// <summary>
    /// The grass where a prey stands is soon eaten: prey slower than this pace gain less and standing ones nothing.
    /// 0 lets prey graze without walking.
    /// </summary>
    public float GrazingPace { get; set; } = 0;
    /// <summary>Number of food items. An eaten item reappears elsewhere at once.</summary>
    public int Items { get; set; } = 0;
    public float ItemEnergy { get; set; } = 1;
    public float EatRadius { get; set; } = 3;
    /// <summary>0 scatters items over the whole arena; otherwise they grow in this many round patches.</summary>
    public int Patches { get; set; } = 0;
    public float PatchRadius { get; set; } = 40;
    /// <summary>
    /// Energy lost with a poisonous item. 0 = all items are good. Otherwise they come in two kinds that look different, half of each.
    /// One is good and the other poisonous, drawn anew for every life, so prey can only find out by tasting. Scripted prey eat both.
    /// </summary>
    public float Poison { get; set; } = 0;
    /// <summary>How many times during a life the good and the poisonous kind swap, evenly spread.</summary>
    public int Swaps { get; set; } = 0;
}

/// <summary>
/// Prey that must eat to live, in generational mode. They eat while they graze: slower than half their top speed and not hiding.
/// They feel how full they are. Scripted prey never go hungry.
/// </summary>
public sealed class HungerRecipe
{
    /// <summary>Steps until a full prey at rest starves. 0 = prey never go hungry.</summary>
    public int PreyLasts { get; set; } = 0;
    /// <summary>Steps of grazing that fill an empty prey. Together with preyLasts it decides how much of their lives prey must graze.</summary>
    public int PreyMeal { get; set; } = 150;
    /// <summary>How much faster hunger grows at top speed: 2 = three times as fast. Grows with the square of speed.</summary>
    public float Activity { get; set; } = 2;
}

public sealed class HidingRecipe
{
    /// <summary>A nearly motionless prey can hide: it is safe and invisible but earns no pasture income.</summary>
    public HidingMode Mode { get; set; } = HidingMode.None;
    public int Refuges { get; set; } = 0;
    public float RefugeRadius { get; set; } = 12;
    /// <summary>How long prey must keep still before they are hidden. Meanwhile they earn nothing and can be caught.</summary>
    public int SettlingSteps { get; set; } = 0;
}

/// <summary>What keeps prey from noticing predators.</summary>
public sealed class VigilanceRecipe
{
    /// <summary>
    /// Share of the time that prey moving slower than half their speed graze with their head down and hardly notice predators.
    /// They still see each other.
    /// </summary>
    public float HeadDown { get; set; } = 0;
    /// <summary>How far prey with their head down notice predators, as a share of their vision. 0 = not at all.</summary>
    public float HeadDownSight { get; set; } = 0;
    /// <summary>Prey raise or lower their head only this often.</summary>
    public int BoutSteps { get; set; } = 25;
    /// <summary>Distance at which prey notice a motionless predator, as a share of their vision. Grows to all of it at the predator's full speed.</summary>
    public float StillVisibility { get; set; } = 1;
}

public sealed class AttackRecipe
{
    public float KillRadius { get; set; } = 5;
    /// <summary>Steps a predator needs after a kill before it can attack again.</summary>
    public int HandlingSteps { get; set; } = 80;
    /// <summary>The same after an attack that does not kill.</summary>
    public int FailedAttackSteps { get; set; } = 15;
    /// <summary>Successful attacks needed to kill a prey that has no time to heal in between.</summary>
    public int Bites { get; set; } = 1;
    /// <summary>Steps until a nearly dead prey is healthy again.</summary>
    public int HealingSteps { get; set; } = 300;
    /// <summary>Success chance is crowd^-confusion. 0 = no confusion, 1 = one divided by the crowd.</summary>
    public float Confusion { get; set; } = 1;
    public float ConfusionRadius { get; set; } = 30;
    /// <summary>none: one predator is enough. helpers: needs helpersNeeded nearby. flanking: pays for attacking from several sides.</summary>
    public Cooperation Cooperation { get; set; } = Cooperation.None;
    public int HelpersNeeded { get; set; } = 2;
    /// <summary>Success chance without cooperation, for the helpers and flanking rules.</summary>
    public float SoloSuccess { get; set; } = 0.1f;
    public float AssistRadius { get; set; } = 30;
    /// <summary>A kill is split among all predators within this distance. 0 = the killer keeps everything.</summary>
    public float ShareRadius { get; set; } = 0;
}

/// <summary>Prey that are poisonous, and the looks by which predators may tell them from harmless ones.</summary>
public sealed class DefenceRecipe
{
    /// <summary>
    /// How many of the prey in each world are poisonous. 0 = none. They and the harmless ones are two species: each breeds only among
    /// itself, and gets a share of prey.population that matches its share of prey.count.
    /// </summary>
    public int Poisonous { get; set; } = 0;
    /// <summary>Energy a predator loses with every bite into a poisonous prey. Killing one brings nothing.</summary>
    public float Cost { get; set; } = 0.5f;
    /// <summary>
    /// Every prey has a look between two extremes. Usually the two species look completely different. Here one of them or both inherit
    /// their looks, so that they can come to look like the other species or unlike it. Scripted prey keep the usual looks.
    /// </summary>
    public Looks LooksEvolve { get; set; } = Looks.None;
    /// <summary>
    /// Which extreme is which is drawn anew for every world, as predators see it. So no predator is born knowing what a look means; it
    /// can only find out by biting.
    /// </summary>
    public bool LooksRedrawn { get; set; } = true;
}

public sealed class SignalRecipe
{
    public bool Enabled { get; set; } = false;
    /// <summary>Chance per step that a prey seeing a predator signals whether it wants to or not.</summary>
    public float Involuntary { get; set; } = 1;
    /// <summary>Share of prey born with the involuntary signal. The others warn nobody unless they signal on purpose.</summary>
    public float InvoluntaryShare { get; set; } = 1;
    /// <summary>Whether the brain can also signal on its own.</summary>
    public bool Voluntary { get; set; } = false;
    /// <summary>Whether deliberate calls vary smoothly in loudness. Otherwise they are fully on or off.</summary>
    public bool Graded { get; set; } = false;
    /// <summary>
    /// Loudness of a deliberate call made while no predator is in view, as a share of one made while seeing a predator.
    /// At 0 only a frightened prey has a voice, which gives others something worth listening to. The effort costs the same
    /// either way, so calling for no reason never pays. Raise it to 1 by schedule to leave the silence to the brain.
    /// </summary>
    public float CalmVoice { get; set; } = 1;
    /// <summary>Brain output needed for an on/off call, from -1 to 1. Graded calls ignore it.</summary>
    public float Threshold { get; set; } = 0.3f;
    public float Range { get; set; } = 120;
    /// <summary>Energy per step of a full signal, even one muted by <see cref="CalmVoice"/>.</summary>
    public float Cost { get; set; } = 0;
}

public sealed class ScentRecipe
{
    public bool Enabled { get; set; } = false;
    public int Cells { get; set; } = 64;
    /// <summary>Share of scent that remains after each step.</summary>
    public float Persistence { get; set; } = 0.99f;
    /// <summary>Share of scent that spreads to neighbouring cells at each scent update.</summary>
    public float Spread { get; set; } = 0.4f;
    /// <summary>Distance of the two smelling points ahead of the creature.</summary>
    public float Reach { get; set; } = 12;
}

public sealed class SpeciesRecipe
{
    /// <summary>Creatures per world.</summary>
    public int Count { get; set; } = 32;
    /// <summary>How many of them follow a hand-written strategy instead of an evolved brain.</summary>
    public int Scripted { get; set; } = 0;
    /// <summary>Number of genomes that evolve, over all islands.</summary>
    public int Population { get; set; } = 256;
    public Grouping Grouping { get; set; } = Grouping.Unrelated;
    public int FamilySize { get; set; } = 8;
    public BrainKind Brain { get; set; } = BrainKind.Neural;
    public int HiddenNeurons { get; set; } = 8;
    /// <summary>Neural brains treat left and right as mirror images, so nothing has to be learned twice. The rule brain always does.</summary>
    public bool Symmetric { get; set; } = false;
    /// <summary>
    /// Connections in the neural brain change during life: what a prey did before it ate something good becomes more likely, and less
    /// likely after poison. How much is up to evolution. For prey in worlds with <see cref="FoodRecipe.Poison"/>, and for predators in
    /// worlds with <see cref="DefenceRecipe.Poisonous"/> prey.
    /// </summary>
    public bool Learns { get; set; } = false;
    public float Speed { get; set; } = 1;
    /// <summary>Largest turn per step, in radians.</summary>
    public float MaxTurn { get; set; } = 0.4f;
    public float Vision { get; set; } = 60;
    /// <summary>Degrees. 360 sees all around.</summary>
    public float FieldOfView { get; set; } = 360;
    /// <summary>Distance at which creatures see their own kind.</summary>
    public float NeighbourVision { get; set; } = 150;
    /// <summary>Sees how fast its own kind moves, not only where they are and where they head.</summary>
    public bool SeesNeighbourMotion { get; set; } = false;
    /// <summary>Follows the nearest target (predators) or threat (prey) with its eyes: exact direction, movement, and whether it comes closer.</summary>
    public bool TracksMotion { get; set; } = false;
    /// <summary>Steps at full speed until exhausted. 0 = never tires.</summary>
    public int SprintSteps { get; set; } = 0;
    /// <summary>Steps of rest until an exhausted creature is fresh again.</summary>
    public int RecoverySteps { get; set; } = 300;
    /// <summary>Share of the top speed that costs no stamina. Exhausted creatures hardly get beyond it.</summary>
    public float Cruise { get; set; } = 0.5f;
    /// <summary>Share of the top speed at which scripted creatures move when they neither hunt nor flee.</summary>
    public float ScriptedPace { get; set; } = 0.6f;
    /// <summary>Energy per step at full speed; grows with the square of speed.</summary>
    public float MoveCost { get; set; } = 0.003f;
    /// <summary>Bodies of the same species push each other apart. 0 lets them overlap.</summary>
    public float BodyRadius { get; set; } = 2;
    /// <summary>The whole species starts within this distance of one random place. 0 scatters it over the world.</summary>
    public float StartRadius { get; set; } = 0;
}

public sealed class EvolutionRecipe
{
    public EvolutionMode Mode { get; set; } = EvolutionMode.Generational;
    /// <summary>Generations, or epochs in continuous mode.</summary>
    public int Generations { get; set; } = 250;
    /// <summary>Worlds simulated per generation, over all islands. In continuous mode, the number of permanent worlds.</summary>
    public int Worlds { get; set; } = 48;
    public int Tournament { get; set; } = 5;
    public float EliteShare { get; set; } = 0.03f;
    public float Crossover { get; set; } = 0.2f;
    public float MutationRate { get; set; } = 0.06f;
    public float MutationSize { get; set; } = 0.3f;
    /// <summary>Separate sub-populations (generational mode).</summary>
    public int Islands { get; set; } = 1;
    public int MigrationEvery { get; set; } = 20;
    public int Migrants { get; set; } = 2;
    /// <summary>For this many generations each species evolves against scripted opponents in worlds of its own. Then they meet.</summary>
    public int TrainingGenerations { get; set; } = 0;
}

/// <summary>Energy, birth and death rules. Only used in continuous mode, where there is no fitness function.</summary>
public sealed class EcologyRecipe
{
    public int MaxPrey { get; set; } = 96;
    public int MaxPredators { get; set; } = 16;
    /// <summary>Below these numbers newcomers arrive, so a crash is not the end of the run.</summary>
    public int MinPrey { get; set; } = 12;
    public int MinPredators { get; set; } = 2;
    public float StartEnergy { get; set; } = 1;
    /// <summary>A creature with this much energy gives half of it to a child born next to it.</summary>
    public float BirthEnergy { get; set; } = 3;
    public float BirthRadius { get; set; } = 10;
    public float KillEnergy { get; set; } = 1.5f;
    public float PreyUpkeep { get; set; } = 0.003f;
    public float PredatorUpkeep { get; set; } = 0.004f;
    public int MaxAge { get; set; } = 6000;
}

public sealed class OutputRecipe
{
    /// <summary>Saves genomes every this many generations. 0 keeps only the final ones.</summary>
    public int CheckpointEvery { get; set; } = 50;
    /// <summary>Worlds per assay after the run. 0 skips assays.</summary>
    public int AssayWorlds { get; set; } = 64;
}

public sealed class ScheduleStep
{
    public int Generation { get; set; }
    /// <summary>Dotted setting names and their new values, e.g. "predator.speed": 0.9.</summary>
    public Dictionary<string, JsonNode?> Set { get; set; } = [];
}

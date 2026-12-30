namespace HerdSim.Recipes;

/// <summary>Checks that catch recipes which would run but give meaningless results.</summary>
public static class RecipeRules
{
    public static List<string> Problems(Recipe r)
    {
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }

        Check(r.Name.Length > 0 && r.Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "name must be usable as a folder name.");
        Check(r.World.Size > 0 && r.World.Steps > 0, "world.size and world.steps must be positive.");
        Check(r.Prey.Count > 0, "prey.count must be positive.");
        Check(r.Food.PastureIncome > 0 || r.Food.Items > 0, "prey have nothing to eat: set food.pastureIncome or food.items.");
        Check(r.Food.GrazingPace is >= 0 and <= 1, "food.grazingPace must be between 0 and 1.");
        Check(r.Food.Poison >= 0 && r.Food.Swaps >= 0, "food.poison and food.swaps cannot be negative.");
        Check(r.Food.Poison == 0 || r.Food.Items >= 2 && r.Food.Items % 2 == 0, "food.poison needs an even number of food.items, half of each kind.");
        Check(r.Food.Poison == 0 || !r.Scent.Enabled, "food.poison and scent cannot be combined: brains receive taste in place of scent.");
        Check(r.Food.Poison == 0 || r.Prey.Brain == BrainKind.Neural, "food.poison needs neural prey; the rule brain cannot tell kinds of food apart.");
        Check(r.Food.Poison == 0 || r.Evolution.Mode == EvolutionMode.Generational, "food.poison is for generational mode, where all prey start their lives together.");
        Check(r.Food.Swaps == 0 || r.Food.Poison > 0, "food.swaps needs food.poison.");
        Check(!r.Prey.Learns || r.Prey.Brain == BrainKind.Neural && r.Food.Poison > 0, "prey.learns needs a neural brain and food.poison; there is nothing else to learn from.");
        CheckDefence(r, problems);
        CheckRocks(r, problems);
        Check(r.Hunger.PreyLasts >= 0 && r.Hunger.PreyMeal > 0 && r.Hunger.Activity >= 0, "hunger.preyLasts and hunger.activity cannot be negative, hunger.preyMeal must be positive.");
        Check(r.Hunger.PreyLasts == 0 || r.Food.PastureIncome > 0, "hungry prey live on grass: set food.pastureIncome.");
        Check(r.Hunger.PreyLasts == 0 || r.Evolution.Mode == EvolutionMode.Generational, "hunger is for generational mode; in continuous mode ecology.preyUpkeep makes prey starve.");
        Check(r.Hiding.Mode != HidingMode.Refuges || r.Hiding.Refuges > 0, "hiding.mode is refuges but hiding.refuges is 0.");
        Check(r.Hiding.SettlingSteps >= 0, "hiding.settlingSteps cannot be negative.");
        Check(r.Vigilance.HeadDown is >= 0 and <= 1 && r.Vigilance.StillVisibility is >= 0 and <= 1, "vigilance.headDown and vigilance.stillVisibility must be between 0 and 1.");
        Check(r.Vigilance.HeadDownSight is >= 0 and <= 1, "vigilance.headDownSight must be between 0 and 1.");
        Check(r.Vigilance.BoutSteps > 0, "vigilance.boutSteps must be positive.");
        Check(r.Attack.Bites > 0 && r.Attack.HealingSteps > 0, "attack.bites and attack.healingSteps must be positive.");
        Check(r.Attack.SoloSuccess is >= 0 and <= 1, "attack.soloSuccess must be between 0 and 1.");
        Check(r.Signals.Involuntary is >= 0 and <= 1, "signals.involuntary must be between 0 and 1.");
        Check(r.Signals.InvoluntaryShare is >= 0 and <= 1, "signals.involuntaryShare must be between 0 and 1.");
        Check(r.Signals.CalmVoice is >= 0 and <= 1, "signals.calmVoice must be between 0 and 1.");
        Check(r.Scent.Cells >= 4, "scent.cells must be at least 4.");
        Check(r.Scent.Persistence is >= 0 and <= 1 && r.Scent.Spread is >= 0 and <= 1, "scent.persistence and scent.spread must be between 0 and 1.");
        Check(r.Evolution.Generations > 0 && r.Evolution.Worlds > 0, "evolution.generations and evolution.worlds must be positive.");
        Check(r.Evolution.Tournament > 0, "evolution.tournament must be positive.");
        Check(r.Evolution.Islands > 0 && r.Evolution.Worlds % r.Evolution.Islands == 0, "evolution.worlds must be a multiple of evolution.islands.");
        Check(r.Evolution.Islands == 1 || r.Evolution.Mode == EvolutionMode.Generational, "evolution.islands applies to generational mode; continuous worlds are islands already.");

        int training = r.Evolution.TrainingGenerations;
        Check(training >= 0 && training <= 0.8 * r.Evolution.Generations, "evolution.trainingGenerations must leave at least the last fifth of the run, which the verdicts judge.");
        Check(training == 0 || r.Evolution.Mode == EvolutionMode.Generational && r.Prey.Count > r.Prey.Scripted && r.Predator.Count > r.Predator.Scripted,
            "evolution.trainingGenerations needs two evolving species and generational mode.");

        CheckSpecies(r, r.Prey, "prey", problems);
        CheckSpecies(r, r.Predator, "predator", problems);
        if (r.World.Edges == Edges.Wrap)
        {
            float furthest = new[]
            {
                r.Prey.Vision, r.Prey.NeighbourVision, r.Predator.Vision, r.Predator.NeighbourVision,
                r.Signals.Enabled ? r.Signals.Range : 0, r.Attack.ConfusionRadius, r.Attack.AssistRadius, r.Attack.ShareRadius,
            }.Max();
            Check(furthest <= r.World.Size / 2, $"in a wrapping world no sense or attack may reach further than half of world.size ({r.World.Size / 2}).");
        }
        if (r.Evolution.Mode == EvolutionMode.Continuous)
        {
            Check(r.Prey.Count <= r.Ecology.MaxPrey && r.Predator.Count <= r.Ecology.MaxPredators, "counts exceed ecology.maxPrey or ecology.maxPredators.");
            Check(r.Ecology.MinPrey <= r.Ecology.MaxPrey && r.Ecology.MinPredators <= r.Ecology.MaxPredators, "ecology minimums exceed the maximums.");
            Check(r.Prey.Scripted == 0 && r.Predator.Scripted == 0, "scripted creatures cannot breed, so continuous mode does not support them.");
            Check(r.Ecology.BirthEnergy > 0 && r.Ecology.StartEnergy > 0, "ecology.birthEnergy and ecology.startEnergy must be positive.");
        }
        return problems;
    }

    private static void CheckDefence(Recipe r, List<string> problems)
    {
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        var defence = r.Defence;
        Check(!r.Predator.Learns || r.Predator.Brain == BrainKind.Neural && defence.Poisonous > 0, "predator.learns needs a neural brain and defence.poisonous; there is nothing else to learn from.");
        Check(defence.LooksEvolve == Looks.None || defence.Poisonous > 0, "defence.looksEvolve needs defence.poisonous; without poisonous prey looks mean nothing.");
        Check(defence.Poisonous >= 0 && defence.Cost >= 0, "defence.poisonous and defence.cost cannot be negative.");
        if (defence.Poisonous <= 0) return;
        Check(defence.Poisonous < r.Prey.Count, "defence.poisonous must be less than prey.count: some prey have to be harmless.");
        Check(r.Evolution.Mode == EvolutionMode.Generational && r.Evolution.Islands == 1, "defence.poisonous needs generational mode without islands.");
        Check(r.Predator.Brain == BrainKind.Neural, "defence.poisonous needs neural predators; the rule brain cannot tell looks apart.");
        Check(!r.Scent.Enabled, "defence.poisonous and scent cannot be combined: brains receive taste in place of scent.");
        Check(r.Prey.Scripted == 0 || r.Prey.Scripted == r.Prey.Count, "with defence.poisonous either all prey are scripted or none.");
        Check(r.Prey.Scripted > 0 || r.Prey.Population * defence.Poisonous % r.Prey.Count == 0, "prey.population cannot be divided between the species in the same proportion as prey.count.");
    }

    private static void CheckRocks(Recipe r, List<string> problems)
    {
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        Check(r.Rocks.Count >= 0, "rocks.count cannot be negative.");
        if (r.Rocks.Count <= 0) return;
        Check(r.Rocks.Radius > 0 && r.Rocks.Sight > 0, "rocks.radius and rocks.sight must be positive.");
        Check(r.Hiding.Mode != HidingMode.Refuges, "rocks and hiding.refuges cannot be combined: creatures see them with the same eye.");
        Check(r.World.Edges == Edges.Walls || r.Rocks.Radius + r.Rocks.Sight <= r.World.Size / 2, "in a wrapping world rocks.radius plus rocks.sight may not exceed half of world.size.");
        // Randomly placed circles that keep their distance rarely fit beyond this share of the area.
        float room = r.Rocks.Radius + Simulation.Arena.Gangway / 2;
        Check(r.Rocks.Count * MathF.PI * room * room <= 0.4f * r.World.Size * r.World.Size, "there is no room for that many rocks: lower rocks.count or rocks.radius.");
    }

    private static void CheckSpecies(Recipe r, SpeciesRecipe s, string name, List<string> problems)
    {
        void Check(bool ok, string message) { if (!ok) problems.Add($"{name}.{message}"); }
        Check(s.Count >= 0 && s.Scripted >= 0 && s.Scripted <= s.Count, "scripted must be between 0 and count.");
        Check(s.HiddenNeurons > 0 && s.HiddenNeurons % 8 == 0, "hiddenNeurons must be a multiple of 8.");
        Check(s.FieldOfView is > 0 and <= 360, "fieldOfView must be between 0 and 360 degrees.");
        Check(s.Vision > 0 && s.NeighbourVision > 0, "vision and neighbourVision must be positive.");
        Check(s.SprintSteps >= 0 && s.RecoverySteps > 0, "sprintSteps cannot be negative and recoverySteps must be positive.");
        Check(s.Cruise is >= 0 and < 1, "cruise must be at least 0 and below 1.");
        Check(s.ScriptedPace is >= 0 and <= 1, "scriptedPace must be between 0 and 1.");
        Check(s.FamilySize > 0, "familySize must be positive.");
        Check(s.StartRadius >= 0 && s.StartRadius <= r.World.Size / 2, "startRadius must be between 0 and half of world.size.");
        if (r.Evolution.Mode != EvolutionMode.Generational || s.Count <= s.Scripted || r.Evolution.Islands <= 0)
            return;
        Check(s.Population % r.Evolution.Islands == 0, "population must be a multiple of evolution.islands.");
        int perIsland = s.Population / r.Evolution.Islands;
        Check(perIsland >= 4, "population needs at least 4 genomes per island.");
        int evolving = s.Count - s.Scripted;
        int group = s.Grouping switch { Grouping.Clones => evolving, Grouping.Families => s.FamilySize, _ => 1 };
        int Groups(int creatures) => (creatures + group - 1) / Math.Max(1, group);
        int poisonous = s == r.Prey ? Math.Clamp(r.Defence.Poisonous, 0, evolving) : 0; // a species of their own, so they share no group with the others
        int places = r.Evolution.Worlds / r.Evolution.Islands * (Groups(poisonous) + Groups(evolving - poisonous));
        Check(places >= perIsland, $"population is too large: {perIsland} genomes per island but only {places} places to test them. Lower it or raise evolution.worlds.");
    }
}

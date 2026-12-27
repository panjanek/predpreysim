# herdsim

A command-line simulator that evolves predators and prey from random brains and measures whether herd behaviour
appears: prey staying together, warning each other, predators surrounding prey. It has no window. It writes numbers
for analysis and PNG frames for video.

It is a separate program from the GUI application in `src/`, which inspired it; they share no code.

## Quick start

Needs the .NET 10 SDK. Run from this folder:

```
dotnet build -c Release
dotnet test -c Release

./HerdSim/bin/Release/net10.0/herdsim run recipes/herding.json --seeds 1-4
./HerdSim/bin/Release/net10.0/herdsim report runs/herding
./HerdSim/bin/Release/net10.0/herdsim render runs/herding/seed-1
```

A run of `herding.json` takes about 20 seconds on 16 cores. `render` prints the ffmpeg command that turns the frames
into a video.

## Commands

| Command | What it does |
|---|---|
| `run <recipe.json>` | Evolves one recipe, for one or several `--seeds`. `--set name=value` changes a single setting. |
| `sweep <sweep.json>` | Evolves many variants of a recipe, each with several seeds, side by side. |
| `report <folder>` | Table and PNG chart: one run over time, or a comparison of every run in the folder. |
| `assay <run>` | Repeats the assays (below) with more worlds, for tighter intervals. |
| `render <run>` | PNG frames of the evolved creatures; `--genomes gen-00100` shows an earlier generation. |
| `check <recipe.json>` | Validates a recipe and prints it with every setting filled in. |

`herdsim help` lists all options. Results go to `runs/`, which git ignores. A finished run is never replaced unless
`--overwrite` is given.

## Recipes

A recipe is a JSON file with the settings that differ from the defaults. Comments are allowed, misspelled settings
are errors, and a recipe can build on another one:

```jsonc
{
  "extends": "herding.json",
  "name": "slow-predators",
  "predator": { "speed": 0.9 }
}
```

`check` prints the complete list of settings; [Recipe.cs](HerdSim/Recipes/Recipe.cs) explains each one. The sections:

- `world`, `food`, `hiding`: size, edges, grazing or food items (optionally in patches), refuges
- `attack`: confusion by crowds, handling time after a kill, bonus for helpers or for attacking from several sides
- `signals`: an alarm cue that is involuntary, deliberate, or both
- `scent`: smell of food, prey and predators
- `prey`, `predator`: numbers, bodies, senses, brain (`neural` or `rules`), and grouping: whether creatures in one
  world are `unrelated`, `families` or `clones`
- `evolution`: generations with a fitness score, or `continuous` life with births and deaths; islands; mutation
- `ecology`: energy rules for continuous life
- `schedule`: settings that change at a given generation

A sweep names a base recipe, seeds, `variants` (named sets of settings) and `vary` (lists of values, all combined):

```jsonc
{
  "recipe": "../recipes/herding.json",
  "seeds": [1, 2, 3, 4],
  "variants": { "cue": {}, "no-cue": { "signals.enabled": false } },
  "vary": { "attack.handlingSteps": [0, 40, 80] }
}
```

## What a run leaves behind

| File | Content |
|---|---|
| `summary.json` | Start and end averages, herding verdict, assay results. Read this first. |
| `metrics.csv` | One row per generation. |
| `assays.csv` | All metrics for every assay. |
| `recipe.json` | The complete recipe including the seed. Running it again gives identical results on the same machine. |
| `genomes/` | Final genomes and checkpoints, for `render` and `assay`. |

The main measure is `preyDensity`: how many prey are within 30 units of a prey, divided by what random placement would
give. Prey count as clustered when it averages 3 or more over the last fifth of the generations. They count as herding
only if the density also falls below 75% once they cannot see each other; otherwise a food patch or births beside the
parent may bring them together.

**Assays** rerun the evolved creatures with one thing changed (prey that cannot see each other, deaf prey, signals
delayed by 150 steps, fewer or more predators) from the same starting positions, and compare the prey's death rate.
They show whether a behaviour really protects, which density alone cannot. Continuous worlds first settle for four
epochs. Judge results by several seeds: single
runs vary a lot.

## Findings so far

**Prey form herds from random brains, even when unrelated** (`sweeps/herding-causes.json`, 4 seeds each):

| Variant | Herding | Prey density per seed |
|---|---|---|
| All rules of `herding.json` | 4 of 4 | 8.2, 6.5, 7.6, 8.6 |
| Without confusion by crowds | 4 of 4 | 7.5, 7.2, 8.0, 7.2 |
| Without the alarm cue | 0 of 4 | 1.4, 1.4, 1.6, 1.6 |
| Instant repeated kills, no cue, no confusion | 0 of 4 | 1.3, 1.9, 1.8, 1.0 |

- The involuntary alarm cue decides whether unrelated prey herd. Confusion is not needed.
- Prey actively keep together: density drops from about 7.7 to 3.2 when they cannot see each other. They bunch up
  under threat: without predators the same prey reach only about 3.4.
- Most of the benefit is the warning. Deaf prey die 26-70% more often, prey blind to each other 5-17% more often.
- Herds are small, typically 4 prey out of 32 at a time, about 10 at most in the replay checked.

**Packs surround prey a little, and mostly not because of the flanking rule** (`sweeps/pack-brains.json`, 4 seeds each).
Encirclement at kills, 0 = all on one side, 1 = all around:

| Variant | Normal | Predators blind to each other |
|---|---|---|
| Rule brain, flanking bonus | 0.32 to 0.39 | 0.17 to 0.24 |
| Rule brain, no bonus | 0.25 to 0.32 | 0.15 to 0.20 |

- Predators do use each other's position, but nearly as much without the bonus. Spreading out already pays when prey flee.
- Kills per predator rise with pack size in both variants (about 1.7x and 1.6x from 1 to 6), so that rise alone does not
  prove teamwork.
- Neural predators are unreliable here: one of four seeds never learned to kill.

**No clear herding yet without a fitness function** (`sweeps/ecosystem-controls.json`, 2 seeds each). In the continuous
world, where creatures only live, breed and die, density reaches 18.6 and 26.6, but prey that cannot see each other
stay just as dense: children are simply born beside their parents. With births anywhere density is 7.1 and 7.6 after
100 epochs, and prey blind to each other keep 86% and 66% of it, so at most a small part is herding. With limited food prey spread out
(1.3 and 1.3). Prey stay near the limit of 96 per world, so predators do not regulate them.

**Clones are not enough on their own** (`recipes/herding-clones.json`, 3 seeds): without the cue 1 of 3 herds, or 2 of 3 if
bodies can overlap; with the cue 3 of 3.

**Deliberate alarm calls are possible but rare** (`sweeps/alarm-handover.json`, 6 seeds each). Prey first have an
involuntary cue, which fades out by generation 250. In 1 of 6 seeds clones then kept calling on purpose until the end:
in 44% of the steps with a predator in view and 0.5% of the others. These calls protect: deaf prey die 1.5 times as
often (95% interval 1.3 to 1.7), prey that hear the calls 150 steps late 2.1 times (1.8 to 2.4). Without the cue at the
start it happened in 0 of 6 seeds. One success is too few to say that the cue helps.

## Code

- `HerdSim/Recipes`: settings, merging, validation, schedule
- `HerdSim/Simulation`: one world (`Arena`), split into senses, life (eating, hunting, breeding) and measuring
- `HerdSim/Brains`: what brains receive and control, and the two brain types. A new creature model implements `IBrain`.
- `HerdSim/Evolution`: breeding, evaluation, generational and continuous evolution, assays
- `HerdSim/Output`, `HerdSim/Commands`: files, charts, frames and the command line

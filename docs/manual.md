# Manual

How to use `herdsim`: commands, recipes, results and films. What came out of the experiments is in [findings.md](findings.md).

## Quick start

Needs the .NET 10 SDK. Run everything from the main folder of the repo:

```
dotnet build -c Release
dotnet test -c Release

./HerdSim/bin/Release/net10.0/herdsim run recipes/herding.json --seeds 1-4
./HerdSim/bin/Release/net10.0/herdsim report runs/herding
./HerdSim/bin/Release/net10.0/herdsim render runs/herding/seed-1
```

A run of `herding.json` takes about 20 seconds on 16 cores. `render` prints the ffmpeg command that turns the frames
into a video; `film` (below) makes the video itself if ffmpeg is installed.

## Commands

| Command | What it does |
|---|---|
| `run <recipe.json>` | Evolves one recipe, for one or several `--seeds`. `--set name=value` changes a single setting. |
| `sweep <sweep.json>` | Evolves many variants of a recipe, each with several seeds, side by side. |
| `report <folder>` | Table and PNG chart: one run over time, or a comparison of every run in the folder. |
| `assay <run>` | Repeats the assays (below) with more worlds, for tighter intervals; `--genomes gen-00100` tests an earlier generation. |
| `duel <folder>` | Pits predators of every saved generation against prey of every saved generation, in one run or in every run of a folder. Shows whether both species improve or go round in circles, which a steady catch hides. |
| `render <run>` | PNG frames of the evolved creatures; `--genomes gen-00100` shows an earlier generation. |
| `scout <run>` | Searches many worlds of a run for the clearest examples of a behaviour, as a start for a film. |
| `film <film.json>` | Turns a film file into a video with slow motion, a camera that follows a creature, its brain at work, captions and charts. |
| `thumbnail <run>` | Draws a picture that stands for a video: a predator's brain, its pack around a prey, and a few large words. |
| `check <recipe.json>` | Validates a recipe and prints it with every setting filled in. |

`herdsim help` lists all options. Results go to `runs/`, which git ignores. A finished run is never replaced unless
`--overwrite` is given.

Ten seeds of `recipes/one-world.json` take about 7 minutes on 16 cores with `--jobs 10`. The number of runs at a time and
of threads (`--jobs`, `--threads`) never changes the results.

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

`check` prints the complete list of settings; [Recipe.cs](../HerdSim/Recipes/Recipe.cs) explains each one. The sections:

- `world`, `food`, `hiding`: size, edges, grazing or food items (optionally in patches), hiding anywhere or in refuges,
  time needed to settle. With `food.poison` half of the items are good and the other half cost energy. Prey can tell the two
  kinds apart, but which one is poisonous is drawn anew for every life, so they have to find out; with `food.swaps` it changes
  during a life. With `grazingPace` prey must keep walking to find fresh grass; without it, prey that evolve
  together with their predators may simply stand still.
- `rocks`: round obstacles that nobody can see or walk through. Both species see them coming
- `hunger`: prey that starve unless they graze, and feel how full they are. The settings decide how much of their lives they
  must graze
- `vigilance`: what keeps prey from noticing predators: grazing with the head down, and predators that move slowly. With
  `headDownSight` prey still notice what is close while their head is down
- `attack`: confusion by crowds, handling time after a kill, tough prey that need several bites and heal, bonus for
  helpers or for attacking from several sides
- `defence`: some prey are poisonous. Biting one costs a predator energy and killing it brings nothing, but it survives a single bite if
  `attack.bites` is higher than 1. Poisonous and harmless prey are two species that breed separately. Every prey has a look, and
  predators see looks. Usually the two species look completely different; with `looksEvolve` one or both inherit their looks. Which look
  means poison is drawn anew for every world, so predators have to find out by biting (`looksRedrawn`)
- `signals`: an alarm that is involuntary, deliberate, or both; range, cost, on/off or graded loudness, and how loud a
  call can be while no predator is in view
- `scent`: smell of food, prey and predators
- `prey`, `predator`: numbers, bodies, stamina, senses, brain (`neural` or `rules`), and grouping: whether creatures in
  one world are `unrelated`, `families` or `clones`. Two senses are off by default: `seesNeighbourMotion` (how fast the
  own kind moves) and `tracksMotion` (exact direction and movement of the nearest target or threat). A `symmetric`
  neural brain treats left and right as mirror images. With `learns` good and bad bites change the connections of
  the brain during life, for prey where food is poisonous and for predators where prey are. Children inherit how fast each connection learns, never what a parent learned. With `startRadius` a species starts close together, not scattered.
- `evolution`: generations with a fitness score, or `continuous` life with births and deaths; islands; mutation.
  With `trainingGenerations` each species first evolves against scripted opponents and only then meets the other one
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
| `summary.json` | Start and end averages, verdicts, assay results. Read this first. |
| `metrics.csv` | One row per generation. While species train apart, it mixes evolved creatures and their scripted opponents. |
| `assays.csv` | All metrics for every assay. |
| `recipe.json` | The complete recipe including the seed. Running it again gives identical results on the same machine. |
| `genomes/` | Final genomes and checkpoints, for `render`, `assay` and `duel`. |
| `duel.csv` | Only after `duel`: the prey's score and all metrics for every pair of generations. |

The main measure is `preyDensity`: how many prey are within 30 units of a prey, divided by what random placement would
give. Prey count as clustered when it averages 3 or more over the last fifth of the generations. They count as herding
only if the density also falls below 75% once they cannot see each other; otherwise a food patch or births beside the
parent may bring them together.

Deliberate calls count as alarm calls only if all of this holds: over the last fifth of the generations prey call at least
3% of the time with a predator in view, and more than five times as often as otherwise; both deaf prey and prey that hear
calls late die more (95% interval above 1); and by then the rules neither trigger calls nor mute false alarms.

Eight more verdicts appear when the recipe leaves room for the behaviour. Each needs the behaviour in the last fifth of the
generations and an assay whose 95% interval shows that its owners depend on it:

| Verdict | Behaviour | Proof |
|---|---|---|
| `escapeTogether` | Prey that see no predator, but have a neighbour within 40 units that does, move more than 1.5 times as fast as unaware prey. | More prey die when they see how fast neighbours move 150 steps late. |
| `stalking` | Predators cross the outer half of the prey's sight at no more than half the speed they reach closer by, without just sitting there. | They catch less when prey notice slow predators as early as fast ones. |
| `packHunting` | Predators catch more per head in a pack than alone. | They catch less when they cannot see each other. |
| `learning` | At least 65% of what prey eat is good, where half of the food is poisonous. | They score less when they neither remember nor learn. |
| `predatorsLearn` | Predators are at least twice as choosy as without experience: how much more readily they pick harmless than poisonous prey for a first bite. | They score less when they neither remember nor learn. |
| `warningColours` | The average looks of poisonous and harmless prey are at least 0.3 apart, where 1 is completely different. | Poisonous prey score less when they look like harmless ones. |
| `mimicry` | The average looks are less than 0.3 apart. | Harmless prey score less when they look as different from poisonous ones as possible. |
| `takingCover` | Prey are beside rocks at least twice as often as at random, and at least 1.1 times as often on the side away from a predator as on a random side. | They score less when they cannot see rocks. |

**Assays** rerun the evolved creatures with one thing changed (prey that cannot see each other, deaf prey, signals or
movement seen 150 steps late, hunters that cannot see their prey's movement, hungry prey that always feel starved or always
feel full, fewer or more predators) from the same starting positions, and compare the prey's death rate. Only deaths by
predators count. Below 1, predators catch less.
For prey the report also shows how their score changes, which counts food and the cost of moving as well. That makes assays
without memory (`preyForget`, `predatorsForget`) or without memory and learning (`preyNaive`, `predatorsNaive`) a small intelligence test: how much
are creatures worth that know nothing of their own past?
They show whether a behaviour really protects, which density alone cannot. Continuous worlds first settle for four
epochs. Judge results by several seeds: single runs vary a lot.

## Films

`render` shows a world as it is. `film` tells a story about it: [films/](../films) holds nine, each with the command that
evolves its creatures. `film films` makes them all in `runs/films`; `--stills 12` draws only an overview picture, which is the
quick way to try out changes.

```jsonc
{
  "title": "The pack",
  "run": "../runs/one-world-long-lives/seed-109",   // relative to this file
  "parts": [
    {
      "world": 69, "follow": "predator 1",
      "from": 640, "to": 1918,
      "speed": { "1010": 34, "1082": 14, "1239": 34 },
      "height": { "759": 404, "1082": 140 },
      "captions": [{ "from": 942, "to": 1096, "text": "They wait for each other." }],
      "charts": [{ "title": "prey caught", "lines": ["kills"] }]
    }
  ]
}
```

- All times are simulation steps, so captions, zoom and slow motion stay on their events when the speed changes. `speed` is in
  steps per second, `height` is how much of the world fits on the screen. Both are a number or values at certain steps with
  smooth changes in between.
- Without `follow` the camera shows the whole world. `"camera": "herd"` keeps the group around the creature in the middle.
- In close shots the brain of the creature appears: a network with what flows through it and, in yellow, what it learned in this
  life, or for rule brains what each sense adds to speed and calling. `"brain": false` hides it.
- A part can show another run, world or generation (`"genomes": "gen-00050"`). Parts dissolve into each other for `transition`
  seconds while both keep playing. If they show the same kind of world they share one camera, so only the creatures change.
- `"beside": { "label": "deaf prey", "without": { "deaf": true } }` shows the same world a second time without an ability. The
  abilities are those of the assays, see `Handicap` in [Arena.cs](../HerdSim/Simulation/Arena.cs).
- `"preyColors": "alertness"` shows who is calm, who runs and who sees a predator.
- Charts show `lines` or `events` over a life (see [Measures.cs](../HerdSim/Films/Measures.cs)), or with `generations` a column of
  `metrics.csv`. [FilmScript.cs](../HerdSim/Films/FilmScript.cs) explains every setting.

### A complete video with music

[films/complete/not-programmed.json](../films/complete/not-programmed.json) joins all films into one of six minutes and cuts it to a
song:

```powershell
dotnet run -c Release --project HerdSim -- film films/complete/not-programmed.json --fps 30 --no-frames
dotnet run -c Release --project HerdSim -- film films/complete/not-programmed.json --height 2160 --no-frames    # 4K, 60 frames per second
```

```jsonc
{
  "music": { "file": "song.mp3", "tempo": 86.66667, "start": 1.536, "play": [[0, 44], [12, 52]] },
  "chapters": [
    { "film": "../1-birth-of-a-herd.json", "parts": [{ "bars": 4 }, { "bars": 4 }, { "bars": 4 }, { "bars": 12, "sync": { "539": 8 } }] },
    { "title": "", "run": "../../runs/herding/seed-4", "parts": [{ "bars": 8, "cards": [{ "from": 20, "to": 300, "title": "The end" }] }] }
  ]
}
```

- `chapters` take the place of `parts`. A chapter takes over a whole film with `film`; whatever else it says changes that film, part
  by part. Chapters have their own title and legend, and the command prints when each one begins.
- With `music` the bars of the song are the clock. `start` is the second at which bar 0 begins. Every part gets a length in `bars`,
  and its speed is scaled to fit; the middle of each transition falls on a bar line. `sync` puts decisive steps on a bar: here step
  539 is shown eight bars after the part begins.
- `play` arranges the song: up to bar 44, then again from bar 12. Jumps sound natural between bars where the chords change.
- `cards` are large texts in the middle, for the beginning and the end.
- `--no-frames` sends the pictures straight to ffmpeg. In 4K the frames would fill tens of gigabytes.

The frame rate only decides how often a film looks at its world. Worlds are recorded in simulation steps before anything is drawn and
positions between two steps are interpolated, so 30 and 60 frames per second show the same lives at the same moments.

`scout runs/alarm-calls/seed-37 --for hiding` prints worlds, creatures and steps to start from. What it finds are the clearest of
many worlds, not typical ones; how common a behaviour is, only the assays tell.

### A thumbnail

```powershell
dotnet run -c Release --project HerdSim -- thumbnail runs/warning-colours/seed-510 --world 47 --step 132 --prey 13 --predator 2 --text "THEY LEARN"
```

draws `runs/films/thumbnail.png` (1280 x 720), the picture for the video above. Brain and places are those of that moment: the strongest
senses of this predator, what flows through its network and, in yellow, the connections that learning changed most. Other prey are left
out. `--design` offers `wired` (the default), `split`, `diagonal`, `inside` (one large predator, whose chase is drawn and not recorded)
and `quiet`, or `all` to compare them. The bottom right corner stays free, because YouTube prints the length of the video there.

## Code

- `HerdSim/Recipes`: settings, merging, validation, schedule
- `HerdSim/Simulation`: one world (`Arena`), split into senses, life (eating, hunting, breeding) and measuring
- `HerdSim/Brains`: what brains receive and control, and the two brain types. A new creature model implements `IBrain`.
- `HerdSim/Evolution`: breeding, evaluation, generational and continuous evolution, assays, duels
- `HerdSim/Output`, `HerdSim/Commands`: files, verdicts, charts, frames and the command line
- `HerdSim/Films`: film files, recording, drawing, and the search for scenes

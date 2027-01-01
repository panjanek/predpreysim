# herdsim

A command-line simulator that evolves predators and prey from random brains and measures whether herd behaviour
appears: prey staying together, warning each other or fleeing together, predators stalking, hunting in packs or
surrounding prey. Both can also learn during their lives, and prey can evolve warning colours and mimicry. It has no window. It writes numbers for analysis, PNG frames and films.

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

`check` prints the complete list of settings; [Recipe.cs](HerdSim/Recipes/Recipe.cs) explains each one. The sections:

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

`render` shows a world as it is. `film` tells a story about it: [films/](films) holds nine, each with the command that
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
  abilities are those of the assays, see `Handicap` in [Arena.cs](HerdSim/Simulation/Arena.cs).
- `"preyColors": "alertness"` shows who is calm, who runs and who sees a predator.
- Charts show `lines` or `events` over a life (see [Measures.cs](HerdSim/Films/Measures.cs)), or with `generations` a column of
  `metrics.csv`. [FilmScript.cs](HerdSim/Films/FilmScript.cs) explains every setting.

### A complete video with music

[films/complete/not-programmed.json](films/complete/not-programmed.json) joins all films into one of six minutes and cuts it to a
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

**Deliberate alarm calls evolve from random genes in 14 of 20 runs** of `alarm-calls.json`. Clones graze in the open, see
only what is in front of them and can hide anywhere. In those 14 runs they call in 17-93% of the steps with a
predator in view and in 0-6% of the others. Deaf prey die 1.1 to 6.3 times as often (median 3.2), and in 12 of the 14
runs they hide less than prey that hear. No rule triggers the calls, but the rules help at the start: up to
generation 80 calls made without a predator in view are silent, and by generation 120 this help is gone. The last 40
generations are judged.

`sweeps/alarm-calls-causes.json`, 10 seeds per variant (20-29). The recipe was chosen by looking at these seeds, so the
two long-life variants were repeated on 10 new ones (30-39):

| Variant | Working alarms | On new seeds | Deaf prey die, where alarms work |
|---|---|---|---|
| `alarm-calls.json` (long life) | 7 of 10 | 7 of 10 | 1.1-6.3 times as often |
| No muting at the start | 3 of 10 | 4 of 10 | 1.2-2.9 |
| Short life | 5 of 10 | | 1.4-2.4 |
| Short life, no muting | 3 of 10 | | 1.3-1.5 |
| Short life, graded loudness | 5 of 10 | | 1.2-3.7 |
| Short life, graded, no muting | 1 of 10 | | 1.4 |
| Short life, graded, neural brain | 2 of 10 | | 1.2-1.3 |
| Short life, calls impossible | 0 of 10 | | |

- Muting false alarms at first helps: 24 of 40 runs against 11 of 40 without it, over the three pairs above. For the long
  life alone, 14 of 20 against 7 of 20 could still be chance (p = 0.06).
- Where alarms evolved in the long life, prey die about half as often as where they did not (0.20 against 0.36 per
  1000 steps), but they do not eat more: hiding costs grazing time. That may be why some runs stay silent.
- The brain matters. The rule brain has one gene that links seeing a predator to calling; the neural brain has to
  build that link, and rarely does.
- Whether long life or graded loudness makes alarms more frequent is not settled by these numbers.
- In smaller trials with 7-8 seeds, separate islands, a larger population and more hunters did not clearly help.
- An older approach, an involuntary cue that fades out (`sweeps/alarm-handover.json`, neural brain), left working calls
  in 1 of 6 seeds, and in 0 of 6 without the cue.

**Prey escape together without any signal** (`sweeps/escaping-causes.json`, seeds 61-65). Unrelated prey graze with their
head down 80% of the time and then miss predators, but they still see each other. They evolve to run when a neighbour runs:

| Variant | Escaping together | Prey die, when they see movement late | ... when blind to each other |
|---|---|---|---|
| `escaping-together.json` | 5 of 5 | 1.3-1.9 times as often | 2.3-3.2 |
| Prey never lower their head | 0 of 5 | 0.8-1.0 | 0.7-0.8 |
| Symmetric brain | 5 of 5 | 1.3-1.7 | 1.6-2.4 |
| Prey see where neighbours are, but not how fast they move | not judged | | 2.2-2.9 |
| Involuntary alarm cue instead of visible movement | not judged | 1.7-1.9 (cue heard late) | 0.8-1.1, deaf 2.4-3.2 |

- Head-down grazing is what makes neighbours worth watching. Prey that always look up die less, and neighbours only distract
  them. How fear spreads hardly matters: with visible movement, positions and headings, or a cue, about 0.2 prey die
  per 1000 steps of a prey's life.
- These prey do not herd: density stays at 1.0-1.4.

**Predators hunt as a pack when prey are tough and can be outlasted** (`sweeps/tough-prey-causes.json`, seeds 61-65). No rule
rewards teamwork here. Prey need three bites and heal within 100 steps. Even tired predators run a little faster than prey.

| Variant | Pack hunting | Catch when blind to each other | Kills per head, alone and in a pack of 4 |
|---|---|---|---|
| `tough-prey.json` | 5 of 5 | 0.38-0.62 | 0.10, 0.50 |
| Easy prey, one bite | 0 of 5 | 1.01-1.02 | 2.75, 2.61 |
| Short-winded predators, slower than prey when tired | 0 of 5 | 0.95-1.12 | 0.07, 0.11 |
| The killer keeps everything | 5 of 5 | 0.45-0.78 | 0.09, 0.48 |
| Unrelated predators | 5 of 5 | 0.26-0.73 | 0.09, 0.41 |
| Neural brain, prey toughen step by step | 4 of 5 | 0.42-0.89 | 0.06, 0.45 |

- In `tough-prey.json` 91-93% of the kills have a second predator within 30 units, against 24-27% with easy prey.
- Packs gather on the same prey rather than surround it: encirclement is 0.33-0.39, much like with the flanking bonus above.

**A lone predator learns to stalk** (`sweeps/stalking-causes.json`, seeds 61-65). Prey are faster than a tired predator and
notice slow movement late. For comparison, a scripted predator that simply sprints at the nearest prey catches 0.38:

| Variant | Stalking | Prey caught per predator |
|---|---|---|
| `stalking.json` | 4 of 5 | 1.08, 1.55, 1.85, 0.16, 1.23 |
| Brain not symmetric | 0 of 5 | 0.83, 0.78, 0.15, 0.77, 0.98 |
| Cannot track how prey move | 0 of 5 | 0.14-0.16 |
| Prey notice slow predators as early as fast ones | not judged | 0.25-0.30 |
| Never tires | 0 of 5 | 4.50-4.57, by plain sprinting |

- Stalkers cross the outer half of the prey's sight at 19-26% of their top speed and lose 77-89% of their catch when prey
  notice them early.
- Runs that fail end up sitting still and waiting for prey to come by. That catches 0.14-0.16 and is hard to leave.
- Four of the five brains without symmetry creep too, but never speed up enough close by to pass the verdict.
- Stamina is needed: a predator that never tires has no reason to be clever.

In these three results the other species follows a script. The pack recipe was chosen by comparing a few variants on seeds
1-3, not on the seeds shown here.

**All three behaviours can survive when both species evolve** (`sweeps/*-both-evolve.json`, seeds 71-75). Either both start
from random genes and meet at once, or each first evolves against the script for 100 generations. Unless noted, prey must
walk to find fresh grass:

| Behaviour | From random genes | Trained first | What it is worth |
|---|---|---|---|
| Escaping together, prey graze without walking | 3 of 5 | 5 of 5 | prey that see movement late die 1.3-2.1 times as often |
| Escaping together, prey must walk | 0 of 5 | 0 of 5 | 0.9-1.5 times as often |
| Stalking | 3 of 5 | 2 of 5 | noticed early, predators catch 0.27-0.59 as much |
| Pack hunting | 2 of 5 | 4 of 5 | blind to each other, packs catch 0.15-0.87 as much, the other runs 0.92-1.07 |

- In trials, evolving prey that could graze anywhere stood still, and the stalker crept up on statues. That is why the
  stalking and pack worlds make prey walk.
- Walking prey do not pass the test for escaping together: they stroll at almost half their top speed, and warned ones
  hardly run faster. In 7 of the 10 runs they still die more when they see movement late. Making prey walk more slowly, or
  walking more costly, did not bring the behaviour back in trials.
- All ten stalkers depend on stealth and catch 1.5-2.3 prey. The five that miss the verdict creep at 51-91% of the speed they
  reach close by; the verdict allows 50%.
- Whether predators cooperate depends on them and not on the prey: in a trial that crossed the predators and prey of four runs,
  those that needed each other did so against all prey.
- Both sides keep improving after they meet. Final stalkers catch 2.0 of the final prey, their trained ancestors 1.5.

**One world supports all three at once, but two of them only in a weak form** (`recipes/one-world.json`,
`sweeps/one-world-causes.json`, seeds 91-95). Both species evolve. The table counts the runs in which the assay shows a clear
effect, with the range of that effect:

| Variant | Prey die when they see movement late | Predators catch when noticed early | ... when blind to each other | Kills per head, alone and in a pack of 4 |
|---|---|---|---|---|
| `one-world.json` | 4 of 5, 0.99-1.47 times as often | 5 of 5, 0.56-0.65 as much | 5 of 5, 0.33-0.76 as much | 0.00, 0.57 |
| A lone predator can kill | 5 of 5, 1.08-1.89 | 5 of 5, 0.41-0.47 | 1 of 5, 0.84-1.08 | 0.76, 0.52 |
| Predators start scattered | 0 of 5, 0.99-1.04 | 1 of 5, 0.77-1.02 | 5 of 5, 0.14-0.42 | 0.00, 1.56 |

- All three effects occur together in 4 of the 5 runs. Only pack hunting also passes its verdict, in 5 of 5. Escaping
  together and stalking pass in none: warned prey move just 1.0-1.9 times as fast as unaware ones, mostly below the required
  1.5, and predators approach at 74-94% of the speed they reach close by, not 50%.
- Packs need a world in which a lone predator cannot live. A bite takes half of a prey's health, and by the time the predator
  can bite again the wound has closed. Only predators that strike together kill.
- Such prey must toughen step by step, and before the species meet. In trials, packs that faced them suddenly starved, and
  prey that met weak predators stopped fleeing for good. That also happens when predators start scattered.
- The world was picked on seeds 81-85, where the three effects showed in 4, 5 and 5 of 5 runs. Escaping together passed its
  verdict in 3 of them, stalking in none. It was meant as a mere comparison there. The favourite let grazing prey notice what
  is close (`vigilance.headDownSight` 0.3), but its predators went hungry, and the effects showed in 2, 1 and 5 of 5.

**Longer evolution does not complete the two weak behaviours** (`sweeps/one-world-longer.json`). The same 15 runs were tested
after 350 and after 1,000 generations. The table counts the runs that pass each verdict:

| Seeds | Generations | Escaping together | Stalking | Pack hunting | Clear effects of all three |
|---|---|---|---|---|---|
| 101-110 | 350 | 7 of 10 | 0 of 10 | 10 of 10 | 10 of 10 |
| 101-110 | 1,000 | 8 of 10 | 0 of 10 | 9 of 10 | 9 of 10 |
| 91-95 | 350 | 0 of 5 | 0 of 5 | 5 of 5 | 4 of 5 |
| 91-95 | 1,000 | 3 of 5 | 0 of 5 | 5 of 5 | 5 of 5 |

- Escaping together depends more on the seed than on time. Seeds 91-95 were an unlucky draw. With more time five runs gain the
  verdict and one loses it, which may be chance, and warned prey do not run faster compared with unaware ones (1.07 times the
  earlier ratio, 95% interval 0.89-1.28).
- Predators never creep. Compared with their pace close by, their approach stays the same (0.98 times, 0.94-1.02). In most runs
  it is as slow as in the stalking world, about 0.3 of top speed, but the final dash is missing: close by they move at about
  0.4, there at 0.55. The next section shows why.
- Time does make predators rely more on not being noticed. When noticed early they catch 0.53-0.69 as much, against 0.56-0.84
  after 350 generations, and the effect grew in 13 of 15 runs.
- Packs came to rely more on seeing each other in seeds 101-110, but not in 91-95. One run lost this reliance.

**Both species improve although the catch stays the same.** `herdsim duel runs/one-world-longer` pits predators and prey
of different generations against each other, here every hundredth one on 128 worlds per pair and run. From the time they first
meet, in generation 200, predators always catch 0.55-0.64 prey each from prey of their own generation. The result changes when the
final predators or the final prey take the place of an earlier generation (15 runs, 95% interval):

| Generation | Caught then | Catch of the final predators | Catch from the final prey | Score of the final prey |
|---|---|---|---|---|
| 200 | 0.64 | 1.69 times (1.49-1.92) | 0.46 times (0.37-0.57) | +0.16 (0.10 to 0.22) |
| 300 | 0.63 | 1.22 (1.09-1.37) | 0.67 (0.59-0.76) | +0.13 (0.09 to 0.18) |
| 500 | 0.61 | 1.12 (1.03-1.21) | 0.81 (0.71-0.92) | +0.08 (0.05 to 0.12) |
| 700 | 0.58 | 1.03 (0.98-1.08) | 0.92 (0.81-1.04) | +0.04 (0.01 to 0.07) |
| 900 | 0.58 | 0.97 (0.92-1.02) | 1.03 (0.96-1.10) | 0.00 (-0.02 to 0.02) |

- This is an arms race, not a circle. New predators do not forget how to catch the prey of any generation since they met.
- It slows down. More than half of the progress comes in the first 100 generations after they meet, and after about generation 700
  little or none is left, so there is little reason to run this world any longer.
- The catch alone cannot show progress, and for prey it even misleads. Prey of generation 100 are as hard to catch as the final
  ones, but they move about three times as fast while they notice nothing. By what evolution selects on, food minus the cost of
  moving, they score 0.12 lower.

**Longer lives bring much better prey** (`sweeps/one-world-lives.json`). The world of
`recipes/one-world-long-lives.json` differs from the combined world in one setting: a life lasts 2,100 steps instead of 700. That
takes three times the computing time, so it is compared with three times as many worlds of the usual length. 15 seeds, 350
generations. In a test outside herdsim, the final creatures of the variants met each other in lives of 700 steps:

| Prey evolved with | Caught by the predators of `one-world.json`, compared with its own prey |
|---|---|
| Three times as many lives | 0.41 times (0.29-0.57) |
| Lives three times as long | 0.25 times (0.20-0.31) |

- The likely reason is that luck decides less. Two scorings of the same final prey in different worlds correlate by 0.05 in 96
  worlds of 700 steps, by 0.14 in 288 such worlds and by 0.23 in 96 worlds of 2,100 steps.
- Evolving longer does not replace it: prey from long lives are caught 0.33 times (0.26-0.42) as often as the prey that evolved for
  1,000 generations in short ones, for about the same computing time.
- Predators do not clearly gain. Those from long lives catch as much of the usual prey as the usual ones (1.00 times, 0.83-1.21)
  and less than those of 1,000 generations (0.79 times, 0.67-0.92).
- All three behaviours matter more, whether lives are longer or more. Changes of the death rate, all in lives of 700 steps:

| Variant | Prey see movement late | Predators noticed early | Predators blind to each other |
|---|---|---|---|
| `one-world` | 1.17 (1.11-1.24) | 0.65 (0.61-0.69) | 0.63 (0.52-0.78) |
| `more-lives` | 1.37 (1.24-1.51) | 0.57 (0.52-0.63) | 0.57 (0.45-0.74) |
| `long-lives` | 1.39 (1.26-1.54) | 0.53 (0.48-0.58) | 0.50 (0.37-0.66) |

- With long lives no run passes the `escapeTogether` verdict, against 7 of 15 in short ones. Prey that notice nothing move at
  29% of their top speed instead of 19%, so warned ones no longer move 1.5 times as fast.
- Herds seem to appear more often, in 6 of 15 runs against 1, but that is mostly the time prey have to gather: in lives of
  2,100 steps the usual prey herd in 4 of 15 runs too. Compare densities only between lives of the same length.

**Fewer genomes bring better prey** (`recipes/one-world-small-population.json`, `sweeps/one-world-population.json`). Here 48 prey
genomes evolve instead of 192, in the same number of worlds. Each is judged by about 48 lives per generation instead of 12, and the
computing time stays the same. 15 seeds, 350 generations, lives of 2,100 steps:

| Prey genomes | Caught per world, of 24 | Clear effects of all three | Herds |
|---|---|---|---|
| 192 (`one-world-long-lives.json`) | 2.1 | 13 of 15 | 6 of 15 |
| 96 | 1.4 | 12 of 15 | 7 of 15 |
| 48 | 0.9 | 11 of 15 | 6 of 15 |
| 24 | 0.9 | 8 of 15 | 4 of 15 |

- The prey really are better. In a test outside herdsim, both kinds met both kinds of predators, in 48 worlds per pair and seed.
  Prey from 48 genomes were caught 0.53 times as often (95% interval 0.42-0.66) and scored 0.24 higher (0.08 to 0.40). With 96
  genomes it was 0.66 times (0.51-0.86) and 0.18 (-0.04 to 0.40).
- Part of the lower catch comes from the predators. Those that evolved with the 48 catch 0.68 times as much (0.55-0.84) as the
  usual ones. For good predators, use the larger population. Halving their own population to 24 genomes as well does not make up for
  it: they catch 1.06 times as much (0.85-1.31) as those that evolved with 48.
- Even fewer prey genomes do not pay. Compared with prey from 48 genomes, those from 24 are caught 0.65 times as often (0.47-0.90),
  but they move more and do not score higher (-0.07, -0.23 to 0.09).
- The likely reason is again that luck decides less, since each genome lives four times as many lives. The variant `more-lives`
  above points the same way. It is not proven: a smaller population also changes how fast good genes spread.

**Prey hide behind strangers, not behind copies of themselves** (`sweeps/one-world-population.json`, 15 seeds). When all prey of a
world share one genome, they no longer form herds:

| 48 prey genomes | Herds | Median density around prey, 1 = random placement | Escaping together, clear effect |
|---|---|---|---|
| Strangers in each world | 6 of 15 | 1.75 | 13 of 15 |
| Clones in each world | 0 of 15 | 0.08 | 6 of 15 |

- Clones are less dense than the strangers of the same seed in 14 of 15 runs. Most of them keep clearly apart.
- This fits the idea of the selfish herd, though it does not prove it. Whoever stands behind a neighbour passes the danger on, and
  that pays only if the neighbour carries other genes. The genome of a clone gains nothing.
- Clones do use each other in other ways: they die 3.6 times as often (2.4-5.3) when they cannot see each other.
- Clones did form herds in the world of `herding-clones.json`, with an involuntary alarm. So this result holds for this world only.
- In a trial on 4 seeds, families of 4 or 8 lay in between: 1 and 2 herds, against 3 with strangers and 0 with clones.

**Strong confusion brings reliable herds, but weakens stalking** (`recipes/one-world-confusion.json`). With `attack.confusion` 2, a bite
succeeds with a chance of one divided by the square of the number of prey within 30 units of the predator: 1 in 4 with two prey,
1 in 9 with three. 15 seeds, 350 generations, compared with the same world without confusion. Runs with a clear effect, and the
change of the death rate (95% interval over the runs):

| | No confusion (`one-world-long-lives.json`) | Strong confusion |
|---|---|---|
| Herds | 6 of 15 | 13 of 15 |
| Median density around prey, 1 = random placement | 2.2 | 5.0 |
| Escaping together: prey see movement late | 13, 1.26 (1.17-1.36) | 12, 1.24 (1.15-1.35) |
| Approaching unnoticed: predators noticed early | 15, 0.49 (0.44-0.55) | 10, 0.70 (0.57-0.87) |
| Hunting in packs: predators blind to each other | 15, 0.39 (0.29-0.54) | 15, 0.51 (0.41-0.63) |
| All three | 13 | 8 |
| Caught per world, of 24 | 2.1 | 1.9 |

- Use this recipe to study herds and `one-world-long-lives.json` for all three behaviours at once. This world missed the bar set
  beforehand for replacing the other one, because the three behaviours appear together less often.
- This strength was chosen on four of the 15 seeds. On the other 11, prey herd in 10 runs instead of 3, and all three effects are
  clear in 5 runs instead of 9.
- Predators catch nearly as much as before (0.90 times, 0.85-0.96), but need many more bites: a median of 34 per kill instead of
  7.5. Why it matters less to them whether they are noticed is not known.
- Weaker confusion brought no extra herds (`sweeps/one-world-confusion.json`, 4 seeds). By chance, these four seeds are among the
  best ones without confusion:

| `attack.confusion` | Herds | All three, clear effect |
|---|---|---|
| 0 | 3 of 4 | 4 of 4 |
| 0.5 | 0 of 4 | 3 of 4 |
| 1 | 1 of 4 | 3 of 4 |
| 2 | 3 of 4 | 3 of 4 |

- It does not combine with the smaller population. With 48 prey genomes and strong confusion, prey herd in 7 of the 11 other seeds
  and all three effects are clear in 5.

**Mild hunger makes prey weigh food against danger** (`recipes/one-world-hunger.json`, 15 seeds, 350 generations). In the world
with longer lives, a full prey now starves after 600 steps at rest and three times sooner at top speed, and 150 steps of grazing
fill an empty one. Prey graze whenever they move slower than half their top speed, mostly with their heads down.

- In a test outside herdsim, half of the final prey in each world were made to feel starved, the other half full. With a predator
  within 40 units, those that felt starved grazed 71% of the time, the others 49%, a difference in the same direction in all 15
  runs. They were caught 4.4 times as often (3.4-5.9).
- Prey depend on their own sense of hunger. Those that always feel starved are caught 4.6 times as often as usual (3.4-6.2,
  clearly more in all 15 runs). Those that always feel full are caught 1.35 times as often (1.15-1.57, clearly in 10 runs), and
  9.5 of 24 starve instead of 1.0.
- Most of the collective behaviour stays, but packs matter less. Runs out of 15 with a clear effect, and the change of the death
  rate (95% interval over the runs), all in lives of 2,100 steps and 512 worlds per assay:

| | Without hunger | With hunger |
|---|---|---|
| Escaping together: prey see movement late | 13, 1.26 (1.17-1.36) | 12, 1.21 (1.10-1.33) |
| Approaching unnoticed: predators noticed early | 15, 0.49 (0.44-0.55) | 15, 0.57 (0.50-0.65) |
| Hunting in packs: predators blind to each other | 15, 0.39 (0.29-0.54) | 13, 0.67 (0.54-0.82) |
| All three | 13 | 10 |
| Herds | 6 | 5 |

- This strength of hunger was chosen on four of the 15 seeds. On the other 11, all three effects are clear in 8 runs, against 9
  without hunger.
- Packs matter less because the predators evolve looser ones, which are good enough for hungry prey. In a test outside herdsim the
  final predators of each world hunted the final prey of both, every prey under the rules it evolved with. Prey caught per
  predator, and in brackets the share of the death rate left when predators cannot see each other (15 seeds, 80 worlds each):

| Predators evolved | Prey evolved without hunger | Prey evolved with hunger |
|---|---|---|
| Without hunger | 0.53 (0.36) | 0.53 (0.43) |
| With hunger | 0.39 (0.56) | 0.55 (0.66) |

- The difference lies in the predators. On the same prey, the share left is 1.54 times as high (1.04-2.29) for those from the world
  with hunger. Prey from that world raise it only 1.19 times (1.01-1.39).
- Both worlds have identical predators until generation 200, because these train against scripted prey, which never go hungry. After
  that packs tighten in both, but less with hungry prey: in the end predators are 7.0 instead of 9.4 times as dense around each
  other as with random placement, and need 11 bites per kill instead of 7.5.
- Loose packs catch as many hungry prey as tight ones (1.07 times, 0.92-1.24), but only 0.71 times (0.60-0.85) as many of the other
  prey. So with hungry prey little rewards a tighter pack. A lone predator catches nothing in either world.
- Why loose packs keep up is only partly known. When the same prey always feel full, loose packs do slightly worse compared with
  tight ones (feeling their own hunger against always full: 1.18 times, 1.01-1.37).
- The dose decides (`sweeps/one-world-hunger.json`, 4 seeds). The share of its life a prey must graze is worked out for one that
  walks at 0.3 of its top speed. By chance, these four seeds are among the best ones without hunger:

| `hunger.preyMeal` | Must graze | Escaping together, clear effect | Herds | Caught per predator | Starved per world |
|---|---|---|---|---|---|
| No hunger | - | 4 of 4 | 3 of 4 | 0.52 | - |
| 75 | 15% | 3 of 4 | 1 of 4 | 0.53 | 0.1 |
| 150 | 30% | 3 of 4 | 1 of 4 | 0.61 | 0.7 |
| 300 | 59% | 2 of 4 | 0 of 4 | 1.59 | 2.9 |

- Trials on the same four seeds with test code that is not part of herdsim: predators that starve too ignored how hungry they
  were, and neither grass that runs out nor letting prey stand and watch instead of grazing made a visible difference.

**A final dash pays, but evolution neither finds it nor keeps it.** These tests used the final creatures of the 15 long runs and
test code that is not part of herdsim. The prey stay as they are, only the predators change. Catch compared with the evolved
predators, on 512 worlds per run that were not used to choose the variants:

| Predators | Catch | 95% interval |
|---|---|---|
| Evolved, but approach at most at 0.2 of top speed | 0.64 | 0.54-0.75 |
| Evolved, but dash from 30 units away | 0.75 | 0.64-0.87 |
| Evolved, but wait for each other and dash from 20 with a mate close by | 1.15 | 1.07-1.23 |
| Hand-written pack that approaches at 0.3 and waits, no dash | 1.07 | 0.95-1.20 |
| The same pack, dashing together from 20 | 1.47 | 1.31-1.65 |

- A dash helps only if the pack arrives together, because a kill needs two bites in the same step.
- Creeping slower than 0.3 wastes time. Even the best pack found would fail the stalking verdict, so in this world the verdict
  asks for something that does not pay.
- Noisy selection is not the main reason. Each predator is judged on two worlds, and two such evaluations hardly agree
  (correlation 0.04). But with 8 or 32 worlds each and the same computing time, evolution does no better.
- Mutations are too coarse to keep a dash. A brain of the same size that was taught to copy the best pack catches 1.16 times as
  much as the evolved ones. One round of mutation at the usual `evolution.mutationSize` of 0.3 cuts that to 0.75, while it does
  not harm the evolved predators. After 140 more generations the taught ones reach 0.92 (0.79-1.07). With a size of 0.05 they
  reach 1.36 (1.17-1.58), better in all 15 runs.
- Gentle mutations alone are not enough. In the same 140 generations the evolved predators gain only 5% from them (2-7%). A
  likely reason is that the steps on the way do not pay: a dash without waiting for each other gains little or does harm.
- Most of the gain is surprise. The table above uses prey that have never met such a pack. In a later test on the same 15 seeds
  after 350 generations, the hand-written pack caught 1.54 times as much as the evolved predators (1.36-1.73). After the prey had
  evolved against it for 150 generations, 1.14 times (1.04-1.24) was left.
- Searching harder does not help either. Evolving predators on in 8 times as many worlds, against prey that stayed as they were,
  made them catch 1.37 times as much (1.25-1.51). Once the prey could adapt to them, the lead was gone (1.01, 0.96-1.06).

**Mutations that get gentler over time do not bring the dash either** (`sweeps/one-world-gentler.json`). For both species they
stay at 0.3 until generation 160, when the world is at its hardest, and shrink in steps to 0.05 by generation 310. Each run is
compared with its twin from the same seed, which is identical until then. The first three rows put both kinds of predators
against the usual prey, on 512 new worlds per run:

| 15 runs, 350 generations | Always 0.3 | Gentler |
|---|---|---|
| Prey caught per predator | 0.61 | 0.51 |
| Bites per kill | 7.2 | 9.8 |
| Pace close to prey, share of top speed | 0.49 | 0.51 |
| Pack hunting, verdict | 15 of 15 | 10 of 15 |
| Escaping together, verdict | 7 of 15 | 10 of 15 |
| Stalking, verdict | 0 of 15 | 0 of 15 |
| Clear effects of all three | 14 of 15 | 7 of 15 |

- The gentler predators catch 0.81 times as much (95% interval 0.68-0.96), and 0.80 times on another set of worlds. Their pace
  close by does not change (1.03 times, 0.94-1.12).
- Learning to bite together stalls. Against the same prey, the predators of generation 200 need 12-13 bites per kill in both
  versions. The usual ones get down to 6.8, the gentler ones only to 9.3, and they stop catching more after generation 250. They
  come to rely less on seeing each other and more on not being noticed.
- More prey pass the escaping verdict mainly because unaware prey walk more slowly (0.76 times, 0.64-0.90). Warned prey are not
  clearly faster (1.11 times, 0.98-1.25), and seeing movement late clearly harms them in 11 runs instead of 14.
- There was no dash to keep. In the first 200 generations predators never speed up close to prey: they move at 0.63-0.70 of top
  speed far away and at 0.60-0.64 close by. In the stalking world they creep and speed up close by after about 60 generations.

**Predators that learn to stalk first forget it** (`sweeps/one-world-stalk-first.json`). For 200 generations one bite kills, and
easy prey become alert step by step. Then wounds start to heal while prey stay alert, and prey graze with their heads down again
shortly before the species meet at generation 360. In five trials on seeds 121-125 this taught every run to creep at about 0.28
of top speed and to speed up to 0.52 close by. The full runs are compared with the usual ones of the same seeds. The first four
rows put both kinds of predators against the usual prey:

| 15 runs, species meet for 150 generations | Usual training | Stalking first |
|---|---|---|
| Prey caught per predator | 0.61 | 0.41 |
| Bites per kill | 7.2 | 10.1 |
| Pace far from prey, share of top speed | 0.43 | 0.53 |
| Pace close to prey | 0.49 | 0.59 |
| Pack hunting, verdict | 15 of 15 | 11 of 15 |
| Escaping together, verdict | 7 of 15 | 14 of 15 |
| Stalking, verdict | 0 of 15 | 0 of 15 |
| Clear effects of all three | 14 of 15 | 10 of 15 |

- In the end these predators are faster everywhere instead of dashing: the ratio of the two paces does not change (1.04 times,
  95% interval 0.99-1.10). They catch 0.64 times as much as the usual ones (0.55-0.75).
- Creeping disappears within about 50 generations once prey graze with their heads down.
- Two bites per kill and creeping do not go together. In the trials predators went back to running as soon as prey had their heads
  down 20% of the time. With fully alert prey they kept creeping, but caught only 0.04-0.09 each.
- Alert prey from the very start are a trap: in 13 of 20 trial runs predators learned to sit still and wait for prey to come by.
- Prey pass the escaping verdict more often, but they are not better at surviving: the usual predators catch 1.67 times as many of
  them (1.43-1.95). One possible reason is practice: they grazed with heads down as in the final world for 155 generations, the usual prey for 350.

**Learning and packs evolve side by side, hiding behind rocks does not** (`recipes/one-world-learning.json`,
`sweeps/one-world-learning.json`). The world with longer lives gets 20 rocks and, instead of grass, two kinds of food items. One kind
is poisonous, and which one is drawn anew for every life, so no gene can know it. Every bite tells a prey whether it was good, and
changes the connections of its brain. Verdicts after 350 generations, seeds 211-220 (the comparisons use the first four or six):

| World | Learning | Packs | Hiding behind rocks | Good food | Prey's score |
|---|---|---|---|---|---|
| The recipe | 10 of 10 | 10 of 10 | 0 of 10 | 90% | 36.5 |
| Memory alone, connections stay fixed | 3 of 6 | 6 of 6 | 0 of 6 | 67% | 7.0 |
| Only grass and rocks | - | 6 of 6 | 3 of 6 | - | - |
| Grass, fewer items, 8 predators instead of 4 | 4 of 4 | 3 of 4 | 0 of 4 | 92% | 33.9 |

- Prey learn fast. In the first twentieth of their lives 66% of what they eat is good, in the second 88%, and later 93%. When good and
  poisonous food trade places in the middle of a life (seeds 201-204), the share drops to 34% and is back at 88% after 400 steps.
- Memory cells can do the same, but worse. With fixed connections three runs learn slowly and three hardly at all. On the same six
  seeds the changing connections bring 23 percentage points more good food (95% interval 8-38) and 30 points more score (24-36).
- The intelligence test, as the change of the prey's score when something is erased (mean and range of the 10 runs):

| Erased | Change of score | Clear loss |
|---|---|---|
| Memory | -4.4 (-9.5 to -1.5) | 10 of 10 |
| Memory and learning | -41.8 (-44.5 to -35.4) | 10 of 10 |
| Sight of rocks | -0.6 (-2.1 to 1.6) | 7 of 10 |

- Predators use their memory as well: without it they catch 0.83 times as much (0.73-0.95), clearly less in 6 of 10 runs.
- Rocks mostly stand in the way. Prey are beside them as often as at random (1.05 times), and not more often on the side away from a
  predator (0.91). In one run they even score clearly better when they cannot see rocks. Some grass with fewer items, dearer items or
  more and smaller rocks did not change that (12 runs, seeds 205-208).
- The likely reason is that food lies in the open and brings far more than hiding saves. With grass everywhere, prey live beside rocks
  in 5 of 6 runs, 4.6 to 5.6 times as often as at random. Two of these five miss the verdict narrowly: they are on the side
  away from a predator 1.09 times as often as on a random side, and 1.1 is needed. At least 4 of 6 verdicts had been expected.
- Food in the open also costs other behaviour. No run herds, and in none does it matter whether prey see neighbours flee in time.
  Approaching unnoticed still helps predators, but less than in the world with grass: prey that notice them early die 0.86 times as
  often (0.79-0.93), compared with 0.49.

**Predators learn whom to bite, and that drives warning colours and mimicry** (`recipes/poisonous-prey.json`,
`recipes/warning-colours.json`, `recipes/mimicry.json`, `sweeps/poisonous-prey.json`). Half of the 48 prey are poisonous. The two species
look different, but which look means poison is drawn anew for every world, so no predator is born knowing it. Seeds 501-510, after 200
generations, of which the first 60 are training. In the controls predators keep their memory cells, but their connections do not change
during life:

| Whose looks evolve | Question | Predators learn | Control |
|---|---|---|---|
| Nobody's | Do predators learn whom to bite? | 9 of 10 | 0 of 10 |
| Poisonous prey's | Do they get warning colours? | 9 of 10 | 0 of 10 |
| Harmless prey's | Do they end up looking poisonous? | 10 of 10 | 7 of 10 |
| Both | Do the species end up looking alike? | 10 of 10 | - |

- Without their experience predators score 0.83 less (0.03 to 1.25), which is more than all they earn (0.62). Newborn ones even prefer
  poisonous prey, which mostly stand still. After a fifth of their lives they pick harmless prey two to three times as readily.
- Memory alone is not enough here: in 0 of 10 runs did predators learn with fixed connections.
- Being recognised protects. Where predators learn, poisonous prey die ten times less often than in the control, and mostly stop fleeing:
  they move at 0.16 of their top speed when they see a predator, not 0.96. Harmless prey die 2.7 times less often, because predators
  hunt less. Learning is good for each predator but not for all of them: where all learn, they score 0.62, in the control 0.89.
- Warning colours: poisonous prey that look like harmless ones score 1.03 less (0.12 to 3.95). In 3 of the 10 runs their look stops
  half way between the extremes. In a pilot, prey living in families did no better than strangers.
- Mimicry: ten generations after the species meet, harmless prey score 0.75 less when they are made to look as different from poisonous
  ones as possible, clearly less in 9 of 10 runs and in 0 of 10 controls. In the first 20 generations their look moves 0.29 towards the
  poisonous one (0.03 away from it in the control). That they end up alike proves little by itself: chance does that in 7 of 10 controls.
- Mimicry destroys what it lives on. Once the species look alike, looks tell predators nothing: they stop choosing and in 0 of 10 runs
  still learn. So at the end looking poisonous no longer helps, and the `mimicry` verdict is met in only 1 of 10 runs. It judges the last
  generations; `herdsim assay <run> --genomes gen-00070` shows an earlier moment.
- When both species inherit their looks, no run keeps warning colours, and in none do predators still learn at the end.
- The poison has to grow step by step while predators train. With the full cost from the start, clumsy beginners lose more than they
  gain and give up hunting.

## Code

- `HerdSim/Recipes`: settings, merging, validation, schedule
- `HerdSim/Simulation`: one world (`Arena`), split into senses, life (eating, hunting, breeding) and measuring
- `HerdSim/Brains`: what brains receive and control, and the two brain types. A new creature model implements `IBrain`.
- `HerdSim/Evolution`: breeding, evaluation, generational and continuous evolution, assays, duels
- `HerdSim/Output`, `HerdSim/Commands`: files, verdicts, charts, frames and the command line
- `HerdSim/Films`: film files, recording, drawing, and the search for scenes

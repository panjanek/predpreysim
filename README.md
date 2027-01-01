# Predators and prey that evolve

Small creatures start with random brains. Those that eat and survive leave more offspring, for hundreds of generations. Nobody
programs them to form herds, stalk, hunt in packs or warn each other. This project asks which rules of a world make such behaviour
appear, and tests whether it is real.

| | |
|---|---|
| [![A predator bites into a herd](shots/herd.png)](shots/herd.png) | [![A herd bursts apart](shots/neighbours.png)](shots/neighbours.png) |
| **Herds.** A predator bites into a group and keeps missing, because the crowd confuses it. Rings are alarms. | **Fleeing together.** Most of this herd runs because its neighbours run, not because it saw the predators. |
| [![Four predators close in together](shots/pack.png)](shots/pack.png) | [![A predator passes by poisonous prey](shots/learning.png)](shots/learning.png) |
| **Packs.** Prey heal quickly, so only predators that strike together can kill. They wait for each other. | **Learning.** One bite into poisonous prey (pink) changed this predator's brain (yellow). Now it hunts the blue ones. |

Blue are prey, red are predators. The network on the right is the brain of the circled creature at that moment. The pictures come from
films that the program makes of evolved creatures. They show clear examples, not typical ones; how common a behaviour is, the
experiments below tell.

The repo holds two programs that share no code:

- **herdsim**, in this folder: a fast command-line simulator for experiments. Worlds, creatures and evolution are described in JSON
  files. It writes numbers, charts, pictures and films. Claude, an AI by Anthropic, built it after the ideas of the first version.
- **[v1](v1)**: the original application with a window, where you watch one large world evolve live, computed on the
  graphics card ([video](https://www.youtube.com/watch?v=WRxYPB4dECw)).

## Experiments

Each experiment evolves several independent runs and compares them with runs in which one rule is different. A behaviour only counts if
its owners need it: the evolved creatures live the same lives again without one ability, for example deaf or blind to each other, and
must do clearly worse.

| Question | Answer | Details |
|---|---|---|
| What makes prey form herds? | An alarm that frightened prey give off without wanting to: 4 of 4 runs herd with it, 0 of 4 without. In a richer world, a crowd that strongly confuses predators: 13 of 15 runs instead of 6. | [herds](docs/findings.md#herds), [confusion](docs/findings.md#confusion) |
| Do they flee together without any signal? | Yes, in 5 of 5 runs, if grazing keeps their heads down. They learn to run when a neighbour runs. Prey that always look up do not (0 of 5). | [escaping](docs/findings.md#escaping) |
| Do they warn each other on purpose? | Yes, in 14 of 20 runs, among prey with the same genes. Deaf prey die 1.1 to 6.3 times as often there. | [alarm calls](docs/findings.md#alarm-calls) |
| When do predators hunt in packs? | When prey survive single bites and heal (5 of 5 runs). With easy prey they never do (0 of 5). Nothing rewards teamwork as such. | [packs](docs/findings.md#packs) |
| Can a lone predator learn to stalk? | Yes, in 4 of 5 runs, if it tires, prey overlook slow movement, and its brain treats left and right alike. | [stalking](docs/findings.md#stalking) |
| Does all this work in one world, with both species evolving? | Mostly. Fleeing together, approaching unnoticed and hunting in packs all matter clearly in 13 of 15 runs with long lives, though the first two are weaker than in worlds of their own. | [one world](docs/findings.md#one-world), [long lives](docs/findings.md#long-lives) |
| Is there an arms race? | Yes. Catches stay the same because both sides improve. It slows down, and after about 700 generations little progress is left. | [arms race](docs/findings.md#arms-race) |
| Do prey hide behind each other? | It looks like it: strangers herd in 6 of 15 runs, prey with identical genes in 0 of 15. That fits the idea that only a neighbour with other genes is worth hiding behind. | [selfish herd](docs/findings.md#selfish-herd) |
| Do hungry prey take more risks? | Yes. With a predator nearby, prey that feel starved graze 71% of the time, full ones 49%, and they are caught 4.4 times as often. | [hunger](docs/findings.md#hunger) |
| Can evolution bring about learning? | Yes, in 10 of 10 runs, once brains can change during life. Which food is poisonous differs in every life, and prey find out: first 66%, later 93% of what they eat is good. | [learning](docs/findings.md#learning) |
| Do predators learn whom to bite, and does that change the prey? | Yes, in 9 of 10 runs. Poisonous prey then evolve warning colours and harmless ones come to look like them, until looks tell nothing and predators stop learning. | [warning colours](docs/findings.md#warning-colours) |

In the experiments on fleeing together, packs and stalking, only one species evolved and the other followed a script. In the combined
world both evolve.

Not everything worked:

- In the combined world, predators never evolved a [joint final dash](docs/findings.md#dash), although it pays. Gentler mutations,
  training them to stalk first and longer evolution did not help.
- Prey hardly use rocks as cover when [food lies in the open](docs/findings.md#learning).
- Without a score, where creatures only live, breed and die, there is [no clear herding](docs/findings.md#ecosystem) yet.

[docs/findings.md](docs/findings.md) has all numbers, controls and failed attempts.

## Try it

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download), and [ffmpeg](https://ffmpeg.org) for videos.

```
dotnet build -c Release

./HerdSim/bin/Release/net10.0/herdsim run recipes/herding.json --seeds 4
./HerdSim/bin/Release/net10.0/herdsim report runs/herding/seed-4
./HerdSim/bin/Release/net10.0/herdsim film films/1-birth-of-a-herd.json
```

This evolves 250 generations (about 20 seconds on 16 cores), draws a chart of them and makes the first film in `runs/films`. On another
kind of processor evolution may take a slightly different course, and the film then shows other moments.

An experiment of your own is a small file with the settings that differ:

```jsonc
{
  "extends": "herding.json",
  "name": "slow-predators",
  "predator": { "speed": 0.9 }
}
```

The [manual](docs/manual.md) explains all commands, recipes, results and how films are made.

## Folders

| Folder | Content |
|---|---|
| [HerdSim](HerdSim), [HerdSim.Tests](HerdSim.Tests) | The simulator and its tests |
| [recipes](recipes), [sweeps](sweeps) | Worlds, and experiments that compare many of them |
| [films](films) | Film files, among them [one of six minutes](films/complete/not-programmed.json) cut to music |
| [docs](docs) | Manual and findings |
| `runs` | Results. Not in git, they are large and can be repeated from the recipes |
| [v1](v1) | The original application with its saved worlds and pictures |

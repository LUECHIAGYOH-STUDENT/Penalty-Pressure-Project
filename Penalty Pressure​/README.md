# Penalty Pressure

A VR penalty shootout from the goalkeeper’s point of view. The project targets Unity `6000.6.2f1` and uses the supplied Blender-exported field, goal and striker, with a generated stadium, crowd, floodlights, a touchline referee, goalkeeper gloves and scoreboard.

## Run the game

Open the project in Unity 6, open `Assets/Scenes/Penalty Pressure.unity`, then press **Play**. The stadium dressing, crowd, HUD and gameplay are created when the scene starts. This scene is first in Build Settings; the original `SampleScene` is retained after it.

## How to play

Block each incoming shot with either glove. Saves, goals and wide shots are counted on the live scoreboard.

- **VR:** Move the left and right controllers to block. Press the left controller’s primary button to cycle difficulty. After the shootout, press the right controller’s primary button to restart.
- **Desktop:** Move the mouse to position both gloves. Alternatively use `W`/`S` to move them vertically, `A`/`D` for the left glove and `J`/`L` for the right glove.
- `1`, `2`, `3` select **Rookie**, **Pro** or **World Class**; `P` pauses; `R` restarts.
- Rookie has 8 slower shots, Pro has 10, and World Class has 12 faster, more curved shots. Shot direction and height vary.

OpenXR startup is enabled for Standalone and Android, with Oculus Touch controller profiles enabled. Select Android in Build Settings when preparing a Quest build.

## Model and animation

The field, goal and striker come from the supplied `Assets/blenderFile/Penalty_Kick.fbx`; the field material and stadium are assembled at runtime. The three supplied `.blend` source files are preserved in `Blender Source/` at the project root, outside `Assets` so Unity does not try to import them. Unity creates the striker’s kick animation controller after importing the model. If it has not appeared, use **Penalty Pressure → Prepare Kick Animation** from the Unity menu.

## Audio sources

The game uses a looping stadium ambience, a crowd reaction and a football kick. Source pages and the Pixabay Content License are included here; the clips are embedded in the game rather than offered as standalone downloads.

- [Football stadium ambience](https://pixabay.com/sound-effects/football-stadium-30743/)
- [Crowd cheering](https://pixabay.com/sound-effects/crowd-cheering-6229/)
- [Soccer ball kick](https://pixabay.com/sound-effects/film-special-effects-soccer-ball-kick-37625/)
- [Pixabay Content License](https://pixabay.com/service/license-summary/)

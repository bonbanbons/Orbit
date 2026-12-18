# Orbit · osu!standard field guide

**Choose one thing to improve, then test it on a different song.** A jump pattern you can hit from memory is a good start. Hitting unfamiliar jumps at similar spacing and speed gives stronger evidence that the skill is transferring.

## A practice session

1. **Set a baseline.** Play a familiar difficulty once without restarting. Save the accuracy, misses and mod settings. For longer maps, also compare misses per minute of active play.
2. **Find a repeatable problem.** Check the replay at the worst section. Is the cursor short of the target at the keypress? Do the taps drift late as a burst continues? Look for the same problem in a second play before deciding what to train.
3. **Change one variable.** Start at a pace you can control. For example, play short bursts at 150 BPM until the final notes stay on time, then try 155 BPM. Keep the spacing fixed. For jump practice, hold the tempo steady and increase the spacing.
4. **Check transfer.** Try an unfamiliar map with the same pattern, then revisit your baseline next session. Compare complete attempts under the same conditions. A best play tells you what is possible. Several recent attempts tell you how often you can do it.

This is a suggested routine. [ferret_irl's player advice](https://www.reddit.com/r/osugame/comments/1qwl2le/8_real_tips_to_get_good_from_a_top_20_player/) emphasizes small, measurable goals and building speed gradually. [Almost's consistency guide](https://osu.ppy.sh/community/forums/topics/1542959) suggests choosing maps near the point where full combos become unreliable. For tournament preparation, try one attempt each in the different mod categories used in the [2025 osu! World Cup pools](https://osu.ppy.sh/wiki/en/Tournaments/OWC/2025). Use maps at your own level.

## Find a second map

These [community tags](https://osu.ppy.sh/wiki/en/Beatmap/Beatmap_tags) open searches on osu! Set the star range near your comfortable difficulty. Tags describe what players notice in a map and coverage varies.

| What you see in the replay | What to try |
| --- | --- |
| You stop short on large cursor movements | [Jumps](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22skillset%2Fjumps%22%22) with close targets, then targets farther apart at the same tempo |
| The last few taps drift late | [Bursts](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22streams%2Fbursts%22%22) of 5–9 notes, then longer [streams](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22skillset%2Fstreams%22%22) |
| Timing stays steady but your cursor leaves the stream | [Flow aim](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22streams%2Fflow+aim%22%22) for continuous movement |
| Errors cluster at rhythm changes | [Finger control](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22tech%2Ffinger+control%22%22) with changing tap intervals |
| The order of crowded objects throws you off | [Reading](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22skillset%2Freading%22%22) at a familiar approach rate |
| You lose combo while following a slider | [Slider technique](https://osu.ppy.sh/beatmapsets?m=0&q=tag%3D%22%22tech%2Fslider+tech%22%22) with changing paths and speeds |

## Reading the results

| Signal | What it tells you |
| --- | --- |
| [Star rating](https://osu.ppy.sh/wiki/en/Beatmap/Star_rating) · ★ | Estimated difficulty. Two maps with similar stars can demand very different aim, reading or tapping. Compare the same mod settings. |
| [Accuracy](https://osu.ppy.sh/wiki/en/Gameplay/Accuracy) · acc | How much of the available judgement value you earned. In classic standard, divide `300 × 300s + 100 × 100s + 50 × 50s` by `300 × all objects`, counting misses in the denominator. Lazer also judges slider components. Prefer the reported score accuracy. |
| [Full combo](https://osu.ppy.sh/wiki/en/Gameplay/Full_combo) · FC | A strict FC reaches the maximum combo. A slider break can cost combo without an ordinary miss. Players sometimes count dropped slider ends differently. |
| [Unstable rate](https://osu.ppy.sh/wiki/en/Gameplay/Unstable_rate) · UR | Ten times the standard deviation of hit errors in milliseconds. A player hitting consistently 20 ms late can have low UR. Check the average error too. Lazer already reports real-time UR. For stable at default Double Time, divide the displayed UR by 1.5 to compare in real time. |
| [Performance points](https://osu.ppy.sh/wiki/en/Performance_points) · pp | How much a play is worth under osu!'s performance model. The [standard calculator](https://github.com/ppy/osu/blob/master/osu.Game.Rulesets.Osu/Difficulty/OsuPerformanceCalculator.cs) accounts for aim, speed, accuracy, reading, Flashlight and mistakes. Recalculations can change old values. |
| [Performance rank](https://osu.ppy.sh/wiki/en/Ranking) | Your position by total pp in the selected ruleset, globally or within your country. A smaller number is higher. Rank can move when other people play. Ranked score has a separate leaderboard. |

**Why a 100 pp play might add very little.** The [weighting system](https://osu.ppy.sh/wiki/en/Performance_points/Weighting_system) multiplies each eligible best play by `0.95^(position − 1)`. A 100 pp play in tenth place contributes about 63 pp. Other plays can move down or be replaced, so the net gain can be much smaller. A separate bonus rewards breadth. [Ranked and Approved maps](https://osu.ppy.sh/wiki/en/Beatmap/Category) can award pp. Loved, Qualified and locally generated drills earn none.

## Grade and mastery

[Grade thresholds differ between clients](https://osu.ppy.sh/wiki/en/Help_centre/Upgrading_to_lazer). For passing osu!standard plays, use the highest grade whose conditions are met.

| Grade | Lazer | Stable |
| --- | --- | --- |
| SS | 100% | 100% |
| S | At least 95% and no misses | Over 90% 300s, at most 1% 50s and no misses |
| A | At least 90% | Over 90% 300s, or over 80% with no misses |
| B | At least 80% | Over 80% 300s, or over 70% with no misses |
| C | At least 70% | Over 60% 300s |
| D | Lower passing result | Lower passing result |

**Mastery is a coaching judgment.** osu! awards grades for individual plays. To check whether a difficulty is ready for a new mod, look for repeated high-accuracy clears with no misses on the same settings, then check the combo and slider breaks. A single SS establishes a peak. Retesting on another day checks consistency.

## Which mod should I try?

| Goal | Experiment |
| --- | --- |
| Read patterns with fewer visual cues | [Hidden · HD](https://osu.ppy.sh/wiki/en/Gameplay/Game_modifier/Hidden_%28lazer%29) removes approach circles and fades objects. Try it on a familiar map before switching songs. |
| Land jumps more precisely | [Hard Rock · HR](https://osu.ppy.sh/wiki/en/Gameplay/Game_modifier/Hard_Rock_%28lazer%29) flips the field vertically, raises circle size by 30% and raises approach rate, overall difficulty and HP drain by 40%, capped at 10. Smaller circles and tighter timing both matter. |
| Increase tapping pace | [Double Time · DT](https://osu.ppy.sh/wiki/en/Gameplay/Game_modifier/Double_Time_%28lazer%29) defaults to 1.5×. A 160 BPM map becomes 240 BPM. Lazer lets you try smaller steps such as 1.05× for practice. |
| Separate sequence mistakes from speed limits | [Half Time · HT](https://osu.ppy.sh/wiki/en/Gameplay/Game_modifier/Half_Time_%28lazer%29) defaults to 0.75×. A 160 BPM map becomes 120 BPM. Work back toward the original rate. Custom HT and DT rates are unranked. |

[AR](https://osu.ppy.sh/wiki/en/Beatmap/Approach_rate) controls how early objects appear, [OD](https://osu.ppy.sh/wiki/en/Beatmap/Overall_difficulty) affects timing windows and [CS](https://osu.ppy.sh/wiki/en/Beatmap/Circle_size) controls object size. Higher values mean less preview time, stricter timing and smaller targets respectively. At 180 BPM, quarter-beat spacing gives 12 notes per second. At the same BPM, half-beat spacing gives six. Check the rhythm before comparing speeds.

## How much evidence do you have?

An account score can establish a pass, grade and accuracy. The [API's score data](https://osu.ppy.sh/docs/index.html#score) also indicates whether an online replay exists. Detailed analysis needs the [replay](https://osu.ppy.sh/wiki/en/Client/File_formats/osr_%28file_format%29) and the [matching difficulty file](https://osu.ppy.sh/wiki/en/Client/File_formats/osu_%28file_format%29). A different revision of the same song can have different timing or positions. Reconstructed keypresses and cursor samples are estimates. Verify ambiguous misses in the game, especially around stacks, sliders and closely spaced notes.

[Fumen's standard skill analysis](https://github.com/DerTesti/fumen/blob/0fd0530aa5ba24ff642ff6ba524c583915cfe753/src-tauri/src/osu_skills.rs) and [map recommender](https://github.com/DerTesti/fumen/blob/0fd0530aa5ba24ff642ff6ba524c583915cfe753/src-tauri/src/recommend.rs) illustrate why the map matters. A clean jump map gives little evidence about long streams. If your history lacks a pattern, try a few representative maps before treating it as a weakness.

NPC WALK PATTERN - a code mod for Meitou (Kenshi)
=================================================

NPC groups walk at a calm pace instead of running everywhere, leaders wait for members who fall behind, and groups walk close
together in simple shapes (pairs, columns, squares, wedges, loose clusters) that move a little, like people walking together.
Leaders call out to stragglers, groups greet each other in passing, and everyone walks at a slightly different pace. Groups close up
before a narrow gate, gather when they stop, and close up when they see an enemy.

Without the mod, patrols, caravans and travellers round towns often run from place to place for no reason, and the leader never waits, so
slow members trail far behind. With it, group leaders walk, and slow down while a slow member is far behind. Groups still run when they
fight, flee, chase, answer an alarm or carry someone out of town.

Your own squads are left alone, and so are groups another code mod drives, war and raid marches, and anyone in a fight.


SETTINGS (Esc > Settings > Mods > NPC Walk Pattern)
---------------------------------------------------
  NPC Walk Pattern       On / Off for the whole mod. (On)
  Pace                   Walk unless there's a reason / Keep speed, stay together / Off. (Walk unless there's a reason)
                         "Keep speed" keeps the game's speed but leaders still wait for slow members.
  Shapes (experimental)  On / Off. (On) Groups walk close together in pairs, columns, squares, wedges or loose clusters, spaced
                         like your own squads on the march, and close up in narrow places. Only members walking with the leader
                         take a place. In testing groups came out shorter than without it, but in town they rarely keep the full
                         shape.
  Spacing                50% to 150% space between walkers, used only with Shapes on. (100%)
  Include animal herds   On / Off: with Shapes on, groups made only of animals walk in a loose crowd too. (Off)
  Talk                   On / Off. (On) Leaders call out when someone falls behind ("Keep up!" - "Coming!"), when they stop after a
                         long walk and when they move off, and two groups passing close greet each other: comrades, friends,
                         strangers, or a cold word between enemies. The lowest-ranked speaks first, politely. Only when the game
                         is in English.
  Varied walking pace    On / Off. (On) Everyone walks at a slightly different pace (up to 12% slower than the game's walk), and
                         people walking on their own now and then slow to a stroll for a few seconds. Running is never slowed.
  Gather when they stop  On / Off. (On) When a group's leader has stood still for a while (10 seconds) with nowhere to go, travellers
                         gather in small circles facing each other, soldiers stand in a rank facing their leader's way, and a
                         caravan parks its beasts with its people round them looking out. Needs Shapes on.
  Close up near enemies  On / Off. (On) A group that sees or hears an enemy nearby (the game's own senses decide) closes up:
                         soldiers form a block, caravans and travellers walk tighter, and the leader may warn the others. It
                         opens up again 10 seconds after the enemy is out of reach. Needs Shapes on.
  Show shapes            On / Off. (Off) See the shapes: leaders glow in their group's colour (blue soldiers, yellow caravans,
                         green travellers, red bandits, brown herds), walkers on their place glow dimmer, walkers away from it
                         glow white. A key for it can be set under Controls ("NPC Walk Pattern: show shapes").

Changes take effect within a second.


WHAT THE SHAPES DO
------------------
- Only members walking with the leader take a place; members at a job or in a shop are left alone.
- When a group changes shape (a narrow street, someone joining or leaving), each walker takes the new place nearest to it, so
  people do not walk through each other.
- Shapes are not stiff: the group stretches and widens a little and each walker drifts round its place. In narrow places the
  group keeps tight.
- Many walkers have a walking buddy they keep beside them.
- A group reads its leader's path ahead, so it closes up a few seconds before a narrow gate even round a corner, and spreads out
  again only once its last member is through.
- A group that stops gathers (circles, a rank, a parked caravan) where there is room; in a building or an alley it keeps its shape.


STATUS
------
F10 menu, row "NPC Walk Pattern: status": leaders held, whether the pace part is on, groups shaped and squeezed, and what was said.
Console: "npcwalk status", "npcwalk dump" and "npcwalk show" (shows or hides the shapes).


GOOD TO KNOW
------------
- Nothing is saved in the save game. A save made with the mod loads without it, and the other way round.
- Only groups near you (in the loaded area) are touched; groups far away move by Meitou's own rules. Patrols and travellers near you take
  a little longer to get places, because they walk.
- The pace part uses one internal method of the game. If a Meitou update changes it, pace switches itself off with a line in log.txt.
- Gathering turns the members of a stopped group to face each other (or their leader's way, or outwards). They see where they face,
  so a circle of travellers facing in notices less behind it.


CHANGES
-------
1.4.0  Groups close up before a narrow gate by reading their leader's path, and spread out only once through. New: "Gather when they
       stop" and "Close up near enemies".
1.3.1  Show shapes marks walking followers right.
1.3.0  Living shapes, walking buddies, talk, varied walking pace, Show shapes.


REQUIREMENTS AND INSTALL
------------------------
Needs the newest Meitou (built and tested on 0.27.1-nightly.20261207). Subscribe on the Workshop (or put the NpcWalkPattern folder in Kenshi\mods) and
enable NPC Walk Pattern in the Meitou launcher (code mods go last in the list). Works with data mods of any kind.

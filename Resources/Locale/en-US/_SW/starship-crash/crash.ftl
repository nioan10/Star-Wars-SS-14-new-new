sw-starship-crash-sender = Planetary traffic control
sw-starship-crash-sender-balmora = Sobrik traffic control
sw-starship-crash-warning-neutral = "Attention, emergency frequency! An unidentified vessel is losing altitude. Leave the impact area immediately!" Impact site ({$x}, {$y}). Impact in {$seconds} seconds.
sw-starship-crash-warning-freighter = "Sobrik, this is Quartz! Repulsors have failed, we are losing altitude! Pull up! PULL UP!" Impact site ({$x}, {$y}). Impact in {$seconds} seconds. Clear the danger zone!
sw-starship-crash-warning-republic = "All stations, this is Sobrik. Republic transport on radar. It is falling! Leave the area immediately!" Impact site ({$x}, {$y}). Impact in {$seconds} seconds.
sw-starship-crash-warning-empire = "Sobrik, this is Sentinel. Both engines have stopped. Clear the impact area! Crew, brace for impact!" Impact site ({$x}, {$y}). Impact in {$seconds} seconds.
sw-starship-crash-recorder-republic = [head=2]Republic flight recorder[/head]
    Co-pilot: Take her in nose first?
    Commander: There are people down there. Give me starboard thrust.
    Co-pilot: No response!
    Commander: Hold it with me. Just a little longer...
sw-starship-crash-recorder-empire = [head=2]Imperial flight recorder[/head]
    Pilot: Port repulsor lost. Orders to eject?
    Commander: Purge the codes first.
    Pilot: Memory clear, sir.
    Recording ends.
ent-SWStarshipCrashInstantEffect = Starship crash
    .desc = Warns of a starship crash, followed by a destructive impact after 15 seconds.
ent-SWStarshipCrashRepublicRecorder = Republic flight recorder
    .desc = A recovered flight recorder with its final log accessible.
ent-SWStarshipCrashEmpireRecorder = Imperial flight recorder
    .desc = A recovered flight recorder with its final log accessible.
ent-SWStarshipCrashEngine = Burnt starship engine
    .desc = The scorched remains of a starship engine. Its repulsors are fused and the casing is split open.
ent-SWStarshipCrashRepublicCrate = Republic survival equipment crate
    .desc = A surviving crate of Republic field equipment.
ent-SWStarshipCrashEmpireCrate = Imperial survival equipment crate
    .desc = A surviving crate of Imperial field equipment.

ent-SWStarshipCrashHull = Torn starship hull
    .desc = A scorched and twisted piece of starship plating.
ent-SWStarshipCrashWing = Starship wing section
    .desc = A shattered wing section with melted fittings.
ent-SWStarshipCrashCockpit = Starship cockpit wreckage
    .desc = Part of a ruined cockpit, with torn wiring and smashed instruments.

ent-SWStarshipCrashInstantEffectSilent = { ent-SWStarshipCrashInstantEffect }
    .desc = A starship falls at the selected location, with a destructive impact after 15 seconds.
    .suffix = No announcements

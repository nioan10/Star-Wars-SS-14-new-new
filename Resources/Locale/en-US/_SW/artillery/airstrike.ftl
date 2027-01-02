ent-SWAirstrikeInstantEffect = Imperial airstrike
    .desc = Hold the left mouse button at the center of the 60×20 tile strip, drag in the flight direction, and release. After a six-second radio report, three bombers drop up to 36 charges. Walls and trees survive.
ent-SWAirstrikeFlareInstantEffect = Signal drop
    .desc = Click the drop point for an eastbound flight, or hold and drag in the desired direction. A bomber drops a signal flare with red smoke for two minutes.
sw-airstrike-radio-sender = Imperial aviation
sw-airstrike-radio-report = All Imperial forces! Moving in on target. Strike center by GPS (X {$x}, Y {$y}). Heading {$direction}.
sw-airstrike-direction-n = north
sw-airstrike-direction-ne = northeast
sw-airstrike-direction-e = east
sw-airstrike-direction-se = southeast
sw-airstrike-direction-s = south
sw-airstrike-direction-sw = southwest
sw-airstrike-direction-w = west
sw-airstrike-direction-nw = northwest

ent-SWAirstrikeInstantEffectSilent = { ent-SWAirstrikeInstantEffect }
    .desc = Hold the left mouse button at the center of the 60×20 tile strip, drag in the flight direction, and release. After six seconds, three bombers drop up to 36 charges. Walls and trees survive.
    .suffix = No announcements

# Iron Foundry V2: traversal

The IronFoundry scene now uses a physical maximum-length rope (DistanceJoint2D).
RMB anchors, Q reels, releasing Q keeps the rope attached for swinging. A/D pumps
the swing. Space detaches with an upward kick while retaining horizontal velocity.
R or dash releases the tether. An attached physical rope ignores offscreen recall.

A new anchor and the first arrival at that anchor each refill the air jump and
air dash. A wall cling or wall jump also refills both. Arrival only grants once
per anchor. Jumping while reeling does not require releasing Q first.

Hold A/D toward a solid wall to cling while falling; release it to slide at up to
2.5 units/second. Space kicks away at horizontal speed 9 and the configured jump
speed. A 0.24 second reattach delay prevents immediate re-grabs. Both steel and
cyan solid walls support these wall actions. Air-hook triggers do not.

Wall climbing: hold toward the wall and W/Up to ascend, or S/Down to descend.
Once caught, vertical input alone retains the grip. Keep only the toward-wall
input to stop and hold; release all movement input to slide, or press away to
leave the wall. Up + toward also starts a climb from the floor. Space still
wall-kicks, and Shift releases the grip for a dash. An attached spear takes
priority over wall climbing; R recalls it to allow another wall catch.
The capsule sweep stops ascent at ceilings and descent at floors. No ledge
teleport, stamina restriction, map edits or new image assets are introduced.
Default ascent/descent speeds are 5.5/4.5 units/second, acceleration is 40.
Dedicated hold/climb/slide poses follow the wall side without changing aim.

New tuning is serialized in MagneticSpearTraversal2D. Existing movement/combat
values continue to come from the imported player database.

The V2 route: training dock, swing hangar, wall well, momentum line, quench vault,
exhaust spire. Ten checkpoints, an optional upper route, roof exit at y=96.
Tilemaps keep the original material separation. The previous layout is saved
as a separate scene under Scenes/Backups before the rebuild.

Editor menu: Tools > Iron Foundry > Rebuild for Swing and Wall Jump.
Play-mode checks: Tools > Iron Foundry > Run Traversal Physics Checks.
Report: output/IronFoundry/traversal-checks.txt.

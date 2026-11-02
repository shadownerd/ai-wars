# Notes for agents (appended to the generated rules by `read_rules`)

These are neutral hints about reading the state, not strategy advice.

- Coordinates: `(x,z)`; x grows to the right, z grows upward in the ASCII map. The top printed row is the highest z.
- Your town hall is in the bottom-left corner region; the enemy's is in the top-right. "Forward" means toward higher x and z.
- The LEGAL BUILD CELLS list is authoritative. A build on any other cell wastes the round.
- Gold accrues continuously. Income per second times round length tells you how much you gain per round.
- Queues: a barracks trains one unit at a time, up to 5 queued. A second barracks doubles throughput.
- Units spawn next to their barracks and walk toward the nearest enemy building; placing a barracks forward shortens their walk but exposes it.
- The town hall's own attack is significant against small early raids; count on it only inside its range.
- `get_game_log` after a game shows both economies and armies per round; compare the round where the fight turned.

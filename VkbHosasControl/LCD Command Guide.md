# OCS-LCDs command guide

For live production quotas, open **Grid Management → Grid Production Manager** while seated. Select a free **Production Quotas LCD** on that grid and choose **Start Stream**. Use **Add another LCD** for each additional screen. Start and stop each stream separately. The read-only Auto Production table shows one item per row. Vertical lines separate priority (H, M or L), stock, queued, minimum, target, cargo and need. A dash marks a missing minimum or target for cargo-only orders. The legend repeats every page. Use a wider LCD for long names and five-digit quantities. It keeps updating after you leave the seat and resumes when the world loads with the plugin. **Stop Stream** restores the previous display without pausing production. Experimental in Single Player and for Multiplayer Play Test hosts.

Open **Grid Management → OCS-LCDs** and search Functions by the OCS name or the command from [MMaster’s Automatic LCDs 2 guide](https://steamcommunity.com/sharedfiles/filedetails/?id=407158161). See also the [original Workshop project](https://steamcommunity.com/sharedfiles/filedetails/?id=822950976). Choose functions visually. Pasting SE1 script commands does not configure a panel.

This reference covers 48 commands in 45 headings. **Available** means the main reading or action is present in the local 1.6.40 build. **Partial** means the source, units, behavior or scope differs materially. **Planned for OCS** identifies development work. **Req Future SE2 Support** marks a missing block or interface in the inspected Single Player 4.1.1.97 and Multiplayer Play Test 4.2.0.1570 builds. It makes no prediction about Keen’s release plans. The last four rows separate specific roadmap options from their parent commands.

| SE1 command | Status | OCS function | How it works | Related searches |
| --- | --- | --- | --- | --- |
| Inventory | Available | Cargo contents, Stock target, Stock quotas | Group items by category, filter by name or category and set individual or multiple quotas. Blank targets use configured Grid Cargo Manager quotas. | InventoryX, InventoryS, InventoryXS, InventoryNB, InventoryNN, InventoryNNB, InventoryNNBX, InventoryNBS |
| InvList | Available | Cargo contents | Show a flat list of quantities from the selected cargo sources. | InvListX, InvListS, InvListXS, InvListNB, InvListNN, InvListNNB, InvListNNBX, InvListNBS |
| Missing | Available | Stock quotas, Stock target | Choose Shortage by category to group deficits. Set an exact item and quantity per line or use container quotas. | MissingNB, MissingNN, MissingNNB |
| MissingList | Available | Stock quotas, Stock target | Choose Shortage for a flat list without category headings. Fulfilled items disappear. | MissingListNNB |
| Cargo | Available | Cargo, Free cargo | Choose Cargo containers in Storage type. SE2 uses mass capacity. | CargoX, CargoP, CargoBar |
| CargoAll | Available | All inventories, Connected cargo | Include production and weapon inventories by mass. Connected cargo follows permitted mechanical and reciprocal connector links. A missing or over-budget scan shows N/A. | CargoAllX, CargoAllP, CargoAllBar |
| Power | Available | Power flow, Generation, Power demand, Power margin, Battery | Separate battery input and output, group power by block type or select generators. Generation excludes battery discharge. | PowerX, PowerP, PowerV, PowerBar, PowerIn, PowerOut, PowerInX, PowerOutX, PowerInBar, PowerOutBar, PowerInP, PowerOutP |
| PowerStored | Available | Battery | Choose Stored / capacity, Percent or a bar. Select a bank or individual blocks. | PowerStoredX, PowerStoredP, PowerStoredV, PowerStoredBar |
| PowerSummary | Available | Power summary | Show measured consumption, total output including battery discharge, and spare capacity. | PowerSummaryX, PowerSummaryP, PowerSummaryV, PowerSummaryBar |
| PowerUsed | Available | Power used | Measure served load including charging or choose blocks for individual inputs and maximum input. |  |
| PowerUsedTop | Available | Top consumers | Choose a group or individual blocks and rank 1 to 24 loads. The default is five. |  |
| PowerTime | Available | Battery, Reactor endurance, Power endurance | Estimate reactor time or combined battery and loaded fuel time at current net load. Enter target minutes for a bar or alert. Excludes future resupply and changing demand. | PowerTimeX, PowerTimeP, PowerTimeBar |
| Charge | Req Future SE2 Support | Jump drive charge | Jump drive charge and combined charge need a working drive reading. Use Battery for stored ship power. | ChargeX, ChargeBar, ChargeSum, ChargeSumX, ChargeSumBar |
| ChargeTime | Req Future SE2 Support | Jump charge time | Requires jump drive charge rate and capacity. | ChargeTimeX, ChargeSumTime, ChargeSumTimeX |
| Damage | Available | Build integrity, Damaged blocks, Repair list | Select damaged blocks, unfinished blocks or both. Read construction and health separately, with grid cells. | DamageX, DamageC, DamageNoC, DamageXNoC, DamageXC |
| Docked | Available | Docked grids, Docking list, Connectors | List linked ships and their local connectors. Use Unlocked only to find empty ports. | DockedE, DockedCN, DockedCNE |
| BlockCount | Available | Count by type, Block count | Count blocks by SE2 display type on the seated grid. Filter by type name or pick types. |  |
| EnabledCount | Available | Enabled blocks | Count switched-on equipment. Choose Disabled only to find the rest. |  |
| ProdCount | Available | Production | Count actively crafting item converters, such as assemblers and refineries. Choose Idle only to investigate downtime. |  |
| Working | Available | Working blocks, Thrusters, Lights, Drills, Open doors, Connectors, Landing gear | Use Pick blocks to list named equipment and status. For an SE2 group, show the working count, individual blocks or both. Offline only lists exceptions. | WorkingX |
| PropBool | Partial | Switch property, Enabled blocks, Working blocks, Seat occupancy, Landing gear, Connectors | Choose a readable on/off control and customize both labels. Supports settings exposed by OCS Control Panel, not arbitrary SE1 property IDs. |  |
| PropFloat | Partial | Number property, Mechanisms, Battery, Hydrogen, Oxygen | Choose a numeric Control Panel setting. Game values without a readable control may need dedicated telemetry. |  |
| Details | Partial | Block details, Mechanisms | List readable numeric settings, switches and choices. Filter by label. Excludes private text, command controls and SE1-specific detail strings. | DetailsX, DetailsNoN, DetailsNoNX |
| Amount | Available | Item capacity | Estimate units using mass and known stack limits. Infer a single permitted or loaded item or enter an exact name for mixed and empty holds. Multiple inventories on one block remain separate from this estimate. | AmountX, AmountBar |
| Oxygen | Partial | Oxygen | Tank level, flow and estimated duration work. Vent pressure and oxygen farms require separate game readings. | OxygenX |
| Tanks | Available | Hydrogen, Oxygen | Select tanks and choose Stored / capacity, Percent or Net flow. | TanksV, TanksP, TanksX, TanksBar |
| Echo | Available | Text | Add a literal heading or line of text. |  |
| Center | Partial | Centered text | Use native panel alignment for a fully centered layout. Mixed live alignment uses approximate spacing. Snapshots support per-row alignment. |  |
| Right | Partial | Right text | Right-align the whole native panel or use approximate offsets on mixed live layouts. Snapshots support per-row alignment. |  |
| HScroll | Available | Scrolling text, Scroll right | Scroll long text in either direction once per second in Live mode. A snapshot captures one frame. | HScrollR |
| CustomData | Req Future SE2 Support | Block custom data | Requires a player-editable custom data field on blocks. Use Text to write a message directly in the layout. |  |
| TextLCD | Available | Mirror LCD text | Copy visible text from another native LCD or a non-mirroring text board on the grid. No self-links, chains, images or graphic feeds. |  |
| Time | Available | Time | Show local time in 24-hour format with seconds. | TimeC |
| Date | Available | Date | Show the local date as yyyy-MM-dd. | DateC |
| DateTime | Available | Date and time | Display the local date and time to the minute. | DateTimeC |
| Countdown | Available | Countdown | Type a local deadline as yyyy-MM-dd HH:mm. The clock stops at zero. | CountdownC, CountdownR |
| Pos | Available | Position, Block position, LCD position | Read seat or LCD block coordinates. Choose functional blocks for XYZ or GPS format. | PosXYZ, PosGPS |
| Altitude | Available | Altitude, Sea altitude | Read ground clearance or height above the nearby planet’s reference radius in metres. | AltitudeSea |
| Speed | Available | Speed, Speed km/h, Speed mph | Display ship speed in m/s, km/h or mph. | SpeedKmh, SpeedMph |
| Accel | Available | Acceleration | Estimate the size of the velocity change per second. The first reading and long sample gaps show N/A. |  |
| Gravity | Available | Gravity strength, Gravity, Natural gravity, Artificial gravity | Compare total gravity with the contributions from natural sources and block generators in g. | GravityNatural, GravityArtificial, GravityTotal |
| StopDistance | Available | Stopping distance | Estimate braking distance from available thrust, mass, velocity and gravity at the current attitude. | StopDistanceBest |
| StopTime | Available | Stopping time | Estimate braking time at the current directional braking force. Missing braking data shows N/A. | StopTimeBest |
| ShipMass | Available | Ship mass, Dry mass, Connected mass | Show grid physics mass, estimated dry block mass or the accessible connected assembly. Set kg for a target bar. Static bodies may lack physics mass. | ShipMassBase |
| Mass | Available | Cargo, All inventories | Choose Mass / capacity for selected holds or read all measurable local inventory mass. | MassX, MassP |
| Occupied | Available | Seat occupancy | Count occupied seats or list empty seats. Does not display pilot identities. |  |
| Dampeners | Available | Dampeners | Show On, Off or Relative. |  |
| Distance | Available | GPS distance, LCD to GPS, Block to GPS | Measure from the seat, LCD block or selected functional blocks to a unique visible GPS name. Block to GPS also accepts pasted GPS coordinates. |  |
| Oxygen · vents | Req Future SE2 Support | Vent pressure | Requires a working vent with room pressure or leak telemetry. | OxygenLevel, OxygenLevelX |
| Oxygen · farms | Req Future SE2 Support | Oxygen farm output | Requires oxygen farm production telemetry. |  |

## Options and limits

The guide counts command names once. Variant searches return the closest function and its limits. Formatting suffixes and selector syntax are options within those families. Use **Choose blocks** for supported selectors, **Bar** for fill, **Style** and the label for presentation, and percentage rules for warnings. The editor uses local Logic Setups. Native text refreshes while seated, subject to server access. Styled images are still snapshots.

- Stock quotas accept up to 24 lines such as Steel Plate = 100. Use the in-game item name. A separate row per block uses each target for each block. Blank targets read Grid Cargo Manager quotas for the current save.
- Capacity and endurance are estimates. An empty or mixed inventory needs the exact item name. Reactor endurance uses only fuel inside electricity-producing converters at their present load.
- Live SE2 alignment applies to a whole surface. Use a styled image for precise mixed alignment. Fixed date formats and current-attitude braking estimates cover a subset of SE1 options.
- Automatic script discovery tags, programmable-block arguments, boot screens, linked panels and manual page scrolling are separate from the 48 command names. OCS uses explicit LCD assignments, a 24-row limit and a preview. Linked panels and longer reports remain on the roadmap.

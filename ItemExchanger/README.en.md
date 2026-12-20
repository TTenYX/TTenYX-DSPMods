# Item Exchanger

Adds an **Enable Item Exchanger** checkbox to the vanilla flow monitor. Consumed cargo becomes shared save points; generating cargo spends those points.

## Features

- Normal saves: the native sandbox square is not shown. Checking **Enable Item Exchanger** reveals a separate MOD-owned mode checkbox (unchecked); only ticking that checkbox activates exchange, defaulting to consume. The blue switch changes it to generate.
- Sandbox saves: before the top MOD switch is ticked, vanilla controls remain. Once ticked, the native sandbox square is replaced by the MOD-owned mode checkbox, initially unchecked; tick it to activate, defaulting to consume. The blue switch selects generate/consume and wording uses "item".
- With no cargo filter: consuming handles all cargo and generating produces nothing. Unpriced cargo can be removed while consuming but awards 0 points; unpriced cargo is never generated.
- Choosing consume sets 1.00 s / 120 items per period, i.e. 7200/min (full four-stack blue belt consumption).
- Choosing generate sets 60.00 s / 1800 items per period, i.e. 1800/min (single-stack blue belt output).
- Generation inserts into empty slots and can top up an existing filtered-item stack to the vanilla per-slot limit of 4; points are charged only for items actually inserted, and nothing is inserted or charged when the belt is blocked, the stack is full, or no quota remains.
- Period, target flow and cargo filter can then be edited manually; the exchange rate follows the current monitor settings.
- The cargo filter reuses the vanilla picker, so it lists only items unlocked in the current save's tech tree. The price table still covers all 175 confirmed prices, and the exchange runtime does not add another tech-unlock check.
- The monitor must be powered. Throughput scales with the monitor's own power ratio; no power means no trades. Points per item are not discounted by power.
- Shared points below 1,000,000 use grouped integers; from 1,000,000 onward they use M/G/T suffixes with two fixed decimal places, rounded half up.
- When points are insufficient, only as many whole items as affordable are generated. No negative balance or debt.
- Item prices come from the confirmed 1218 item table, rounded half up to integer points per item. Consuming and generating use the same price.
- Actually removed items are added to the planet factory's consumption statistics; actually inserted generated items are added to its production statistics, visible in the in-game statistics panel.

## Usage

1. Build or open a flow monitor.
2. Check the top **Enable Item Exchanger** checkbox: ordinary saves show no sandbox square; in sandbox that square is replaced by the MOD mode checkbox. The mode is still inactive at this point.
3. Tick the lower MOD mode checkbox: it activates and defaults to consume; use the blue switch to select **Generate item**, and pick a cargo filter item before generating.
4. New saves start at 0 points; old saves start with exchange disabled and a 0 balance.

## Dependencies

- BepInEx 5.4.17
- CommonAPI DSP Mod Save

## Notes

- Newly placed monitors (including blueprint copies) start with exchange unchecked. The shared balance belongs to the save and is not duplicated by rebuilding or copying.
- Balances are isolated per save.

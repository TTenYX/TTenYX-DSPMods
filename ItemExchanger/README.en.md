# Item Exchanger

Adds **Enable Item Exchanger** to the vanilla flow monitor. Recycle cargo for points shared across one save, then exchange points for items on a belt or redeem buildings and supplies inside the vanilla Replicator.

## Exchange inside the Replicator

1. Open the vanilla Replicator; a white **Shop mode** switch row sits on the right of the manufacturing queue header in the order ring **?**, **Shop mode** caption, and switch pill (matching the white of native labels like Directly obtain), with the switch pill's right edge aligned to the native sandbox **Directly obtain** switch right edge below. The switch defaults to off, is stored in the BepInEx config, and is remembered across saves. It never opens the inventory automatically. Hovering the **?** for about 0.3s shows a compact tooltip naming only the source MOD (Item Exchanger); it dismisses on mouse exit and is available whether the switch is on or off.
2. With the switch on, the title becomes **Building shop**: the native item/building tabs, tech-unlock visibility, and manufacturing queue stay unchanged. The bottom recipe tree becomes a quote panel and the round button becomes **Redeem**. Existing queued tasks keep running; the switch does not hide or pause the queue.
3. Only the original shop's 61 buildings and 14 supplies can be exchanged. Other items use the native red disabled style; locked items cannot be exchanged either. Native recipe/item hover tips are preserved.
4. With no item selected, the window matches vanilla: the bottom area collapses to compact height (656), and the quote, quantity box, ± buttons, and round **Redeem** button hide together with the native bottom section while the product grid, tabs, and manufacturing queue stay intact. Selecting an item smoothly expands the window first and then fades in the quote and bottom controls on the vanilla curve; clearing the selection or switching tabs collapses it back after fading out.
5. The quote area uses cards. Along the top are the item icon frame, white item name and tightly paired unit price on the left (the **Unit price** caption stays grey while its value is colored by the item's price tier in white, green, blue, purple, red, orange, or gold), and a **Shared points** card (grey caption, white figure) on the right. Below them sits a status strip with a colored accent pip, and underneath it three equal-height metric cards in a row with top accent bars and large 20 pt values: **Affordable** (white), **Order total** (finished item count × unit price, bright orange), and **Actual** (count / actual points: bright green with a green top bar when fully redeemable, white for partial), with left-aligned captions above each value. The status strip shows white multiplier info for exact multiples (**Native multiplier 4x**), bright orange when rounding a non-multiple up (**Native 2x (rounded up)**), cyan for sandbox-free notices, and orange-red for warnings such as **Not enough points**, **Not unlocked**, **Not exchangeable**, or **Enter 1-1000**; in those cases the round **Redeem** button uses the native disabled style with native hover, press, and disable transitions.
6. The quantity box directly shows and accepts the **actual finished item count**, from 1 to 1000. It does not have to be a multiple of the recipe output or stack size: redemption delivers the entered count without rounding up. Each item remembers its own quantity across item changes and switch toggles. Invalid input never trades, shows **Enter 1-1000**, and reverts to the last valid count on losing focus. While the box is focused, `+`/`-` and Enter do not change the quantity or trigger a trade by mistake.
7. Defaults and ± steps follow the native single-obtain amount:
   - Normal mode: one recipe execution's output (e.g. Conveyor Belt Mk.I yields 3 items per execution); default = native multiplier × recipe output (12 items for Conveyor Belt Mk.I at 4x).
   - Sandbox **Directly obtain** without **Obtain by stack**: 1 item per step; default = native multiplier.
   - Sandbox **Directly obtain** + **Obtain by stack**: one group = the item's stack size (e.g. 300 items for Conveyor Belt Mk.I); default = native multiplier × stack size.
   - ± adds or removes one recipe output or one group. Ctrl multiplies the step by 10, Shift by 100, and Ctrl+Shift by 1000, always clamped to 1–1000 items. Alt+plus fills the affordable count (up to 1000); Alt+minus resets to 1. ± does not respond while the quantity box is focused.
8. Exchange quantity and the native multiplier stay synchronized: native multiplier = ceil(exchange item count ÷ single-obtain amount), allowed to exceed the original 10x cap up to 1000x. Redemption itself always delivers the entered count; after switching shop mode off, native manufacturing uses that synchronized multiplier, so switching back after a non-multiple entry crafts by the rounded-up multiplier (e.g. 4 Conveyor Belt items → native 2x, 6 items crafted natively). Changing the native multiplier externally also updates the exchange quantity.
9. Redemption ignores bag capacity: points are charged for the entered finished item count, and overflow drops on the ground. The full produced quantity is counted as mecha production, matching manufacturing. Monitor power and belt settings are not checked or changed.
10. Sandbox saves spend no points only while **Directly obtain** is on (order total and actual points show 0, the notice is a cyan **Sandbox free**, and the shared points card stays visible for reference). With **Directly obtain** off, normal unit prices apply: affordable count is computed from the shared points balance and points are deducted on delivery; when the balance is insufficient, **Not enough points** is shown and redemption is disabled. The native **Directly obtain**, **Obtain by stack**, **Get useful items**, and **Clear mecha inventory** controls are preserved. Obtain-by-stack applies only in sandbox with Directly obtain enabled: default quantity and ± step equal one stack (e.g. 300 Conveyor Belts, 100 Space Warpers per group), while typing any count from 1 to 1000 delivers exactly that many items without rounding to whole stacks.
11. Turning the switch off restores the **Replicator** title, recipe tree, native **Nx** multiplier display, and **Produce** button without affecting the queue or existing sandbox controls.

The old standalone building shop, its Ctrl+E shortcut, the round energy-bar button, and the flow monitor's **Building shop** button have been removed. Manual redemption in-game now goes through the Replicator's **Shop mode** only.

## Automatic belt exchange

The top **Enable Item Exchanger** switch opens the panel without starting trades or changing the period. The panel shows the selected item, tier-colored unit price, and shared points, followed by the target rate and native measured flow. Measured flow is not the quantity traded. Turning the top switch off restores the vanilla layout and controls.

- Tick **Automatic exchange** to start in **Recycle** mode. Use the right-hand switch to select **Exchange** and output items onto the belt. In sandbox, native free spawning and removal remain available when the top switch is off.
- While automatic exchange is active, the period is fixed at **60 seconds**. Starting it or explicitly switching modes sets the target to **7,200 items per period** for recycling or **360** for exchange. You can still edit the target count and item filter. Trades run as conditions allow, not in batches at one-minute intervals.
- Stopping automatic exchange unlocks the period without restoring an earlier value. Upgrading preserves the per-minute target of active monitors, up to the vanilla limit of 7,200 items per period. Targets already configured for 60 seconds are left as they are.
- Without a filter, recycling handles all cargo and exchange outputs nothing. Unpriced items can be recycled but earn no points and cannot be exchanged. The monitor reuses the vanilla item picker. Prices are shown in white, green, blue, purple, red, orange, or gold by tier.
- Points are charged only for items actually output. Exchange can insert items into empty slots or top up a matching stack to the vanilla limit of 4. Blocked output or full stacks cost nothing. If the balance cannot pay for one item, output stops and **Not enough points** appears. Otherwise it can output as many whole items as the balance allows, with no debt.
- Trades require more than 10% power. The monitor's power ratio scales throughput, not unit price. Recycling and exchange use the same integer price from the confirmed 1218 price list. Factory statistics count items actually recycled as consumption and items actually output as production.
- Shared points below 1,000,000 use grouped integers. Larger values use M/G/T suffixes with two decimal places.

## Usage

1. Build or open a flow monitor.
2. Turn on **Enable Item Exchanger** to see the panel. No trades start yet.
3. Tick **Automatic exchange** to start recycling. To output onto the belt, switch to **Exchange** and select an item.
4. For manual redemption, open the Replicator and switch to **Shop mode**. Saves with no exchange data start at 0 points with all monitors opted out.

## Dependencies

- BepInEx 5.4.17
- CommonAPI DSP Mod Save

## Notes

- Newly placed monitors (including blueprint copies) start with exchange unchecked. The shared balance belongs to the save and is not duplicated by rebuilding or copying.
- Balances are isolated per save.

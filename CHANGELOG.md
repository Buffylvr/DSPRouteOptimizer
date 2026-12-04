# Changelog

## 1.1.0
- Snooze hides the shortage notice entirely; the window shows the time left and an Unsnooze button.
- Scrolling the mouse wheel over the window no longer zooms the game camera behind it.
- The shortage notice can be dragged anywhere on screen; the spot is saved and kept from game to game.
  Double-click it to put it back.
- New ILS demand slots (newly built, or newly set to an item) wait 10 game minutes before they count as short,
  so pasting a big blueprint on a new planet no longer fills the Shortages tab and sets off the alarm
  (`ILS.NewIlsGraceMinutes`).
- Orbital collectors on gas giants count as suppliers of hydrogen, deuterium and fire ice: they are offered as nearer
  sources for short planets and in Route review, show in Supply planets ("OC"), and routes to them are no longer
  listed as "neither planet supplies it any more".
- Setting a route or local receive for an item from the window takes it off the shortage notice at once and keeps it
  out of the alarm for 10 game minutes while its ILS catch up. Still short after that: it alarms again at once.
- Supply planets: tick "No room for more ILS on this planet" to stop suggesting more ILS there (for every item).
  Saved with the game.

## 1.0.0
- First release.
- **Shortages** (left Ctrl + left Shift + I): which items' ILS ran dry (1% overall, or any single ILS 10%+),
  how often and why; ignored items hidden unless shown. Per starved planet: where it comes
  from and the nearest stocked planets. One-click routes and local receive, with confirmation and undo.
- **Supply planets:** per supplier planet, what it can export (rises with Vein Utilization), ships now and an
  estimate of what its ILS can carry, how busy and how often charging its vessels are. Says whether its throughput
  is maximized, or how many more supply ILS would carry all it can make: suggested only when it is near its ILS
  limit and the item is short somewhere or its suppliers together are near theirs.
- **Route review:** nearer suppliers for planets getting an item from far away, short or not, held for 15 game
  minutes. Estimates of ships freed and warp trips saved. **Make suggestions based on my current vessel speed
  (Logistics Carrier Engine research)**, on by default; off uses round trips measured at level 84 (25,500 m/s).
  **Add route**, **Replace** (switches off, without deleting, the farther routes), **Dismiss** (saved). Stale
  routes listed with **Switch off**; **Switch routes back on** undoes every switch-off.
- **ILS shortage alarm:** cluster-wide or per-planet thresholds, sound, snooze and per-item ignore, saved with
  the game.
- English and Simplified Chinese (AI-generated; the author doesn't know Chinese).

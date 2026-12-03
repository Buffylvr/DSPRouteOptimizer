# Changelog

## 1.0.0
- First release. The ILS advisor from the Dashboard Alarms 1.1.0 test builds, as its own mod. Neither mod needs
  the other; with both installed they work together (Dashboard alarms tab, Route Optimizer button in the alarm
  list, the notice under the alarm banner, the same look).
- **Shortages** (Ctrl+Shift+I): which items' ILS ran dry, how often and why. Per starved planet: where it comes
  from and the nearest stocked planets. One-click routes and local receive, with confirmation and undo.
- **Supply planets:** capacity (rises with Vein Utilization), production, own use and shipping per supplier
  planet, how busy and how often charging its ships are, and suggested extra supply ILS for short items.
- **Route review:** nearer suppliers for planets getting an item from far away, short or not, held for 15 game
  minutes. Estimates of ships freed and warp trips saved. **Make suggestions based on my current vessel speed
  (Logistics Carrier Engine research)**, on by default; off uses round trips measured at level 84 (25,500 m/s).
  **Add route**, **Replace** (switches off, without deleting, the farther routes), **Dismiss** (saved). Stale
  routes listed with **Switch off**; **Switch routes back on** undoes every switch-off.
- **ILS shortage alarm:** cluster-wide or per-planet thresholds, sound, snooze and per-item ignore, saved with
  the game.
- English and Simplified Chinese (AI-generated; the author doesn't know Chinese).
- Takes over the ILS settings saved by the Dashboard Alarms 1.1.0 test builds, and treats routes marked "Added by
  Dashboard Alarms" as its own.

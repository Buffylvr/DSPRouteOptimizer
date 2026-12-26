# Changelog

## 1.3.2
- Translations: the last untranslated label now has French, German, Japanese, Korean, Spanish and Russian text.

## 1.3.1
- **Smoother game:** the ILS scan no longer reads every station in one frame (about 9 ms, a stutter every second); it resumes across frames with a small time budget per frame.
- The shortage report is built on a worker thread (it took about 14 ms on a very large save, a stutter every minute).
- Supplier capacity (max production) in the Supply planets tab is counted by Route Optimizer's own spread-out counter, not the game's recount, which stalled big planets for 10-25 ms.
- The shortage notice names the starved planets instead of the item-wide percentage: "Coal: Propus I dry 44%, Muliphein II dry 31%" (planets whose ILS of the item are dry 10%+ of the time, worst first, up to 4 then "N more"). When the alarm trips is unchanged.

## 1.3.0
- **Open Route Optimizer** on the shortage banner always opens on the **Shortages** tab (it used to open on the last tab used).
- Escape closes the Route Optimizer window first, before any game window.
- Route review: the list no longer changes while the window is open (**Refresh list** takes a new one).
- Route review: after you change routes and close the window, the tab re-evaluates for 15 game minutes (config
  `RouteReview.ReevaluateMinutes`) before suggesting again; **Make suggestions now** skips the wait.
- Route review: **Never suggest...** for a planet, its star system or a product, with an **Allow again** list.
- Results of a change show only in the window while it is open; the game's pop-up used to appear hidden under it.

## 1.2.0
- Every language the game offers: English, Simplified Chinese, French, German, Japanese, Korean, Spanish and
  Russian, following the game's language, with English as the fallback. Everything but English was written by an
  AI language model, best effort; corrections are very welcome.
- Japanese, Korean and Russian text now draws with a system font when the game's font lacks the characters.
- The red shortage notice no longer cuts off its second line of text.

## 1.1.1
- Ticking "Don't alarm for this item" takes the item off the shortage notice at once (the notice goes away if it
  was the only one), instead of at the next report.
- Starved planets list their starved ILS by the number the game's station window shows (#planet-station).
- New cause "orbital collectors off" (Hydrogen, Deuterium): the ILS runs dry with nothing on the way while gas giant
  collectors have stock, and its Orbital Collector setting is off. The details say whether one, some or all of the
  starved ILS have it off.
- Mark such ILS as off on purpose, one at a time or all on a planet: they are left out of shortages and the alarm
  while their Orbital Collector stays off. Saved with the game; listed under the item list to unmark.
- A green "!" on the Supply planets tab, and on each item in its list, when a planet would ship more with more ILS.
- "Don't suggest more ILS for <item> (any planet)" in Supply planets: no +ILS suggestions for that item anywhere,
  separate from a planet's "No room for more ILS". Marked items leave the item list; "Show 'no more ILS' items"
  under the list brings them back to unmark. Saved with the game.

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

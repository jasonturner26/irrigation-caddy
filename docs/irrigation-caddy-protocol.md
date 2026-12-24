# How the Irrigation Caddy's web interface works

The controller has no published interface. These notes come from watching its own web pages and testing an
ICEthS1 with firmware 2.0.197 and no valves connected. Other models and versions may differ.
`src/IrrigationCaddy.Controllers.IrrigationCaddy` implements them, and `tests/.../FakeCaddy.cs` imitates them.

The controller has no HTTPS and, unless its password is switched on, no sign-in. **Never make it reachable
from the internet.** Its "done" answers mean only that a request arrived, so read the state back each time.

## Reading

| Request | Answer |
| --- | --- |
| `GET /status.json` | On or off, the running zone and program, seconds left, rain input |
| `GET /dateTime.json` | Its clock. `day` 1 is Sunday, `year` has two digits |
| `GET /js/indexVarsDyn.js?program=1` | One program (1 to 3), as a JavaScript object rather than JSON |
| `GET /js/settingsVarsDyn.js` | Version, zone names and settings, in the same form |
| `GET /calendar.json?start=&end=` | Upcoming program runs, between two Unix times |

Now and then it answers with an HTML page instead of data. Ask again.

`isRaining` is `true` whenever no rain sensor is in use, so it means nothing unless `useSensor1` is also `true`.

## Commands

All are `POST` with form fields.

| Path | Fields | Effect |
| --- | --- | --- |
| `/program.htm` | `doProgram=1`, `z1durHr`, `z1durMin` … `z9durMin`, `runNow=1`, `pgmNum=4` | Runs zones now |
| `/program.htm` | As above without `runNow`, plus the fields below, `pgmNum` 1 to 3 | Saves a program |
| `/stopSprinklers.htm` | `stop=active` | Ends the current zone |
| `/stopSprinklers.htm` | `stop=off` | Switches the controller off |
| `/runSprinklers.htm` | `run=run` | Switches it on |
| `/saveOSettings.htm` | `useMaster=1`, `useSensor1=1`, `isS1Open=1`, `maxZRunTime` | Saves the master valve, rain sensor and longest-run settings |
| `/setClock.htm` | `day`, `date`, `month`, `year`, `hr`, `min`, `sec` | Sets the clock |

Send every field of `/saveOSettings.htm` each time: a tick box that is left out is switched off. With `useMaster` on, output 10
opens together with every zone. Read these back from `settingsVarsDyn.js`, where `isS1Open` is called `isSensor1Open`.

Program fields: `allowRun` (`yes` or `no`), `day_Mon=1` and so on for each weekday, `evenodd` (`0` odd dates, `1` even
dates, left out for neither), `everyNDays` (`0` for none), and for start times 0 to 4 `startTimeN` (`06:30 am`), `stHrN`,
`stMinN`, `meridN`. Start times 1 to 4 count only with `stStatN=1`.

## Traps

- **Off only pauses.** The run goes on, with its countdown further along, when the controller is switched on.
- **Runs sent while it is off, or while the rain sensor is wet, are kept** and start later, although it answers "done".
- A new manual run replaces the current one. One with every zone at zero cancels it, including one that is paused
  or kept as above. Always send that before switching the controller on.
- A zero run does not stop one of the controller's own programs. `stop=active` does, zone by zone.
- A program can overlap a manual run. The status then shows them in turns.
- Zones always run in number order.
- Weekdays apply **as well as** odd or even dates or an interval. With no weekday set, a program never runs.
- The longest-run setting is not applied to runs sent this way.
- Zone names come back altered after saving them. This app never writes them.

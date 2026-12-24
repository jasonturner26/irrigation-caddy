# Irrigation Caddy

A self-hosted replacement for the web interface of Irrigation Caddy sprinkler controllers. It runs in Docker and
works on phones. Everything it uses is free.

- **Dashboard** with widgets that each person arranges: watering now, quick starts, weather, wind, warnings and more
- **Run now** and **Walk**, for watering any zones in any order, checking heads or blowing out pipes
- **Programs that watch the weather.** They wait for a calm spell when it is windy, water drip zones meanwhile, and skip
  for rain and frost. Each says why. Set the minutes yourself, give
  the depth of water a zone needs per week, or let the soil decide.
- **Soil moisture without a sensor**, estimated for each zone from its plants, soil, rain, sun, wind and watering
- **Rehearsals** that note what a program would do and water nothing
- **Setup by talking to an AI.** An assistant such as Claude interviews you, then sets up zones, rules and programs
- **Real measurements**: wind from the nearest airport, and wind and rain from your own weather station if you have one
- **Home Assistant**, with a valve and a soil sensor for each zone and a switch for each program
- **Siri and other shortcuts**, with access keys that do only what you allow
- **Alerts** on iPhone and Android with [ntfy](https://ntfy.sh), in browsers, by email and to a webhook
- **Reports** by zone, day, week and month, with rain and wind beside the watering, water saved by the weather, optional
  costs, a monthly summary and files for a spreadsheet
- Limits for wind, gusts, rain and frost, and local rules such as odd dates or no watering at midday
- Master valve and rain sensor settings, history, and a winter mode that keeps everything off

> **Early version.** It has been tested much more with a pretend controller than with real ones. Reports are welcome.

## Install

You need Docker, and a controller that this computer can reach.

```sh
git clone https://github.com/jasonturner26/irrigation-caddy.git
cd irrigation-caddy
docker compose up -d --build
```

Open `http://<this computer>:8080`. The first visit walks you through creating your account, choosing units and a time
zone, finding the controller, naming your zones and setting where the garden is. Do this straight away, since whoever
opens the page first creates the first account.

To update, run `git pull` and the last command again. Everything is kept in the `irrigation-data` volume, so back that up.

## Keep the controller off the internet

An Irrigation Caddy has no encryption and usually no password, so anyone who can reach it can water your garden.
Never forward a port to it. To use the app away from home, choose one of these:

- **App at home:** keep the app next to the controller and connect to your home with a VPN such as WireGuard or
  Tailscale, or put the app (not the controller) behind a reverse proxy with HTTPS.
- **App in the cloud:** join the cloud machine to your home network with the same kind of VPN, let it reach only the
  controller's address, and put the app behind HTTPS. If that link drops, the app can't reach the controller. Each
  run still ends by itself, because the controller times it.

A reverse proxy must pass WebSockets through for live updates. Alerts in a browser need HTTPS. ntfy and email don't.

## Assistants and shortcuts

Settings, Assistants and shortcuts has the steps. The app speaks the
[Model Context Protocol](https://modelcontextprotocol.io) at `/mcp`. An assistant asks you to sign in and agree, and then
gets an access key, which you can remove at any time. Claude's app and website reach only addresses that are on the
internet with HTTPS. Claude Code works at home too:

```sh
claude mcp add --transport http garden http://<this computer>:8080/mcp
```

Keys also open the web API, with the header `Authorization: Bearer <key>`: for example `POST /api/quick-starts/<id>/run`,
`POST /api/programs/<id>/run` and `DELETE /api/runs/current`. No key can reach accounts, passwords or alert settings.

## Home Assistant

You need an MQTT broker, such as Home Assistant's Mosquitto add-on, and its MQTT integration. Enter the broker's address
in this app under Settings, Home Assistant, and the garden appears there by itself. Opening a zone's valve waters it for
its usual minutes. Through Home Assistant, zones can also reach Google Home, Alexa and Apple Home.

## Good to know

- Every command is checked against the controller's own status. If it didn't obey, you are told.
- The app starts each zone itself and the controller times it. If the app stops, the current zone ends on time and no other
  starts, and programs don't run until it is back. A free service such as [Healthchecks.io](https://healthchecks.io) can
  tell you when that happens: enter its address under Settings, Alerts.
- Programs stored in the controller know nothing about the weather and would water on top of the app's. The Programs page
  offers to move them over and switches them off in the controller.
- Without a recent weather report, programs run as usual and say so.
- Weather comes from [Open-Meteo](https://open-meteo.com), which needs no key and is free for non-commercial use. An
  OpenWeather key is optional. Warnings come from Environment Canada and the US National Weather Service, and
  airport reports from the US Aviation Weather Center. The garden's coordinates, rounded to about 100 m or more, are all
  that these services are sent. The rain radar is off until you add it to your dashboard, because your browser then asks
  RainViewer and OpenStreetMap for the map around the garden.
- **Winter mode** switches the controller off and does so again if something else turns it on.
- The app reads zone names from the controller once, then keeps its own. That firmware damages names when saving them.

## Develop

You need the .NET 10 SDK and Node 22.

```sh
dotnet test
Simulator=true dotnet run --project src/IrrigationCaddy.Api    # http://localhost:5080, with a pretend controller
cd src/web && npm install && npm run dev        # the web app, with live reload
```

| Project | Holds | May use |
| --- | --- | --- |
| `Domain` | Zones, programs, runs, settings | Nothing |
| `Application` | The rules, and the interfaces that the outside fulfils | `Domain` |
| `Controllers.IrrigationCaddy` | Everything that knows how the controller talks | `Application` |
| `Controllers.Simulator` | The pretend controller | `Application` |
| `Infrastructure` | The SQLite database, the weather services and the ways to send alerts | `Application` |
| `Api` | HTTP, sign-in and start-up | Everything |

How the Irrigation Caddy behaves is described in
[docs/irrigation-caddy-protocol.md](docs/irrigation-caddy-protocol.md). To use the simulator in Docker, set the environment
variable `Simulator=true`.

MIT licence. Not affiliated with the maker of the Irrigation Caddy.

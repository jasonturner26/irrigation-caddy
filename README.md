# Irrigation Caddy

A self-hosted replacement for the web interface of Irrigation Caddy sprinkler controllers. It runs in Docker,
works on phones, and is built so that other controllers can be added.

> **Early version.** You can water zones, walk the yard testing each one, edit the controller's programs, see a history
> and shut everything down for winter. Weather-aware watering (wind, rain, soil moisture) comes next.

## Install

You need Docker, and a controller that this computer can reach.

```sh
git clone https://github.com/jasonturner26/irrigation-caddy.git
cd irrigation-caddy
docker compose up -d --build
```

Open `http://<this computer>:8080`. The first visit walks you through creating your account, choosing units and a time
zone, finding the controller and naming your zones. Do this straight away, since whoever opens the page first creates
the first account.

No controller at hand? Choose **Simulator** during setup.

To update, run `git pull` and the last command again. Everything is kept in the `irrigation-data` volume, so back that up.

## Keep the controller off the internet

An Irrigation Caddy has no encryption and usually no password, so anyone who can reach it can water your garden.
Never forward a port to it. To use the app away from home, choose one of these:

- **App at home:** keep the app next to the controller and connect to your home with a VPN such as WireGuard or
  Tailscale, or put the app (not the controller) behind a reverse proxy with HTTPS.
- **App in the cloud:** join the cloud machine to your home network with the same kind of VPN, let it reach only the
  controller's address, and put the app behind HTTPS. If that link drops, the app can't reach the controller. Each
  run still ends by itself, because the controller times it.

A reverse proxy must pass WebSockets through for live updates.

## Good to know

- Every command is checked against the controller's own status. If it didn't obey, you are told.
- Programs live in the controller, so they run even when this app is off.
- **Winter mode** switches the controller off and does so again if something else turns it on.
- The app reads zone names from the controller once, then keeps its own. That firmware damages names when saving them.

## Develop

You need the .NET 10 SDK and Node 22.

```sh
dotnet test
dotnet run --project src/IrrigationCaddy.Api    # http://localhost:5080
cd src/web && npm install && npm run dev        # the web app, with live reload
```

| Project | Holds | May use |
| --- | --- | --- |
| `Domain` | Zones, programs, runs, settings | Nothing |
| `Application` | The rules, and the interfaces that the outside fulfils | `Domain` |
| `Controllers.*` | One adapter per kind of controller | `Application` |
| `Infrastructure` | The SQLite database | `Application` |
| `Api` | HTTP, sign-in and start-up | Everything |

**To add a controller,** create a `Controllers.*` project that implements `IIrrigationController` and
`IControllerConnector`, register it in `Program.cs`, and subclass `ControllerContract` in the tests. That runs the same
checks every adapter must pass. How the Irrigation Caddy behaves is described in
[docs/irrigation-caddy-protocol.md](docs/irrigation-caddy-protocol.md).

MIT licence. Not affiliated with the maker of the Irrigation Caddy.

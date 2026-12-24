<img src="https://raw.githubusercontent.com/jasonturner26/irrigation-caddy/main/src/web/public/icon.svg" alt="" width="96">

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
- Light and dark looks, chosen on each device
- Master valve and rain sensor settings, history, and a winter mode that keeps everything off

![The dashboard, with wind, weather, a watering graph and quick starts](docs/images/dashboard.png)

**New here? Go to [Install, step by step](#install-step-by-step).** No experience with Docker is needed.

> **Early version.** It has been tested much more with a pretend controller than with real ones. Reports are welcome.

## Install, step by step

It takes about 20 minutes. You copy a few commands and then answer questions in your browser.

### 1. Check that you have what it needs

- **An Irrigation Caddy that is on your home network.** You need its address, which is the one you type in a browser
  to open its own page, such as `192.168.1.50`. If you don't know it, look for the controller in the list of
  connected devices in your router's app or web page. Open the address in a browser: if the controller's page appears, it's right.
- **A computer that stays on**, on the same network. A Windows PC, a Mac, a Linux box, a home server or a
  Raspberry Pi with a 64-bit system will do. When this computer is off or asleep, programs don't water.

Ask your router to always give the controller the same address (often called a *DHCP reservation*). Otherwise the app can lose it.

### 2. Install Docker

Docker is a free program that runs apps like this one in a sealed box, called a *container*.

<details>
<summary><b>Windows</b></summary>

1. Download [Docker Desktop for Windows](https://docs.docker.com/desktop/setup/install/windows-install/) and run the installer. Keep
   the suggested choices and restart if it asks.
2. Open **Docker Desktop** from the Start menu, accept the terms, and wait until it says that the engine is running. You can skip signing in.
3. In its settings, under **General**, switch on starting Docker Desktop when you sign in.
4. In the Windows power settings, stop the PC from going to sleep.
5. Open a terminal for the next steps: press Start, type `PowerShell` and press Enter.

</details>
<details>
<summary><b>Mac</b></summary>

1. Download [Docker Desktop for Mac](https://docs.docker.com/desktop/setup/install/mac-install/). Choose Apple silicon or Intel: the Apple
   menu, **About This Mac**, says which you have.
2. Open the file, drag Docker to Applications and start it. Wait until it says that the engine is running.
3. In its settings, under **General**, switch on starting Docker Desktop when you sign in.
4. In System Settings, stop the Mac from going to sleep. If macOS asks whether Docker may find devices on your local network, allow it.
5. Open a terminal for the next steps: press Command and Space, type `Terminal` and press Enter.

</details>
<details>
<summary><b>Linux or Raspberry Pi</b></summary>

In a terminal, run Docker's own [install script](https://docs.docker.com/engine/install/), then let your account use Docker:

```sh
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER
```

Log out and in again so that the second line takes effect. Docker starts by itself with the computer.

</details>

**Check it.** In the terminal, type this and press Enter:

```sh
docker run --rm hello-world
```

You should see "Hello from Docker!". If not, make sure that Docker Desktop is open, then try again.

### 3. Start the app

Choose **one** way. Both keep your data in the same place, so you can change your mind later.

#### Way A: from Docker Hub (easiest)

Copy this whole line into the terminal and press Enter:

```sh
docker run -d --name irrigation-caddy --restart unless-stopped -p 8080:8080 -v irrigation-caddy_irrigation-data:/data jasonturner26/irrigation-caddy:latest
```

<details>
<summary>What does that line mean?</summary>

| Part | Meaning |
| --- | --- |
| `-d` | Run in the background |
| `--name irrigation-caddy` | What to call it in other commands |
| `--restart unless-stopped` | Start again after a crash or a restart |
| `-p 8080:8080` | Open the app at port 8080. To use another port, change the first number |
| `-v irrigation-caddy_irrigation-data:/data` | Keep your settings and history outside the container, so that updates don't lose them |
| `jasonturner26/irrigation-caddy:latest` | The app, in its newest released version |

</details>
<details>
<summary>I'd rather use Docker Compose, Portainer or a NAS</summary>

Use this as `compose.yaml`, or paste it as a new stack:

```yaml
name: irrigation-caddy
services:
  irrigation:
    image: jasonturner26/irrigation-caddy:latest
    container_name: irrigation-caddy
    restart: unless-stopped
    ports:
      - "8080:8080"
    volumes:
      - irrigation-data:/data

volumes:
  irrigation-data:
    name: irrigation-caddy_irrigation-data
```

Start it with `docker compose up -d`. Update it with `docker compose pull`, then `docker compose up -d`.

</details>

#### Way B: build it from the source code

Install [Git](https://git-scm.com/downloads) first. Then run these lines one at a time. The last one takes a few minutes the first time.

```sh
git clone https://github.com/jasonturner26/irrigation-caddy.git
cd irrigation-caddy
docker compose up -d --build
```

### 4. Open it and answer the questions

On the same computer, open **<http://localhost:8080>**. Do this straight away, because whoever opens the page first creates the
first account. The app then asks for:

1. **Your account.** Your email is what you sign in with. The password needs at least 10 characters. Keep it somewhere safe, because
   the app can't send you a new one.
2. **Units and time.** Metric or imperial, and your time zone.
3. **Your controller.** Type the address from step 1, press **Find controller**, then **Use this controller**.
4. **Your zones.** Name each one and say what it waters with. Untick those with nothing connected.
5. **Where your garden is.** Search for your town. The weather comes from this.
6. **A second weather source.** Optional. Press **Finish without a key**.

### 5. Try it

1. Open **Run now**, pick one zone and water it for a minute. Look outside: is it the right one?
2. Open **Programs** to set up regular watering. If your controller holds programs of its own, the page offers to move them over.
   Until you do, they water as well.
3. Not sure yet? Switch on **Rehearse only** in a program. It then notes what it would do and waters nothing.

### 6. Put it on your phone

1. Find the address of the computer that runs the app. On Windows, type `ipconfig` in the terminal and look for *IPv4 Address*. On a Mac, it is
   in System Settings under your network's details. On Linux, type `hostname -I` and take the first one.
2. On your phone, on the same Wi-Fi, open `http://` + that address + `:8080`, for example `http://192.168.1.20:8080`.
3. Add it to your home screen from the browser's share or menu button.

To use it away from home, read [Keep the controller off the internet](#keep-the-controller-off-the-internet) first.

## Look after it

**Update.** Your settings and history stay. If you chose way A, run these, then the long line from step 3 again:

```sh
docker pull jasonturner26/irrigation-caddy:latest
docker rm -f irrigation-caddy
```

If you chose way B, run these in the `irrigation-caddy` folder:

```sh
git pull
docker compose up -d --build
```

**Back up.** This saves everything to `irrigation-backup.tar.gz` in the folder that the terminal is in. The app is stopped meanwhile. The file
holds your account and any keys you entered, so keep it private.

```sh
docker stop irrigation-caddy
docker run --rm -v irrigation-caddy_irrigation-data:/data -v "${PWD}:/backup" alpine tar czf /backup/irrigation-backup.tar.gz -C /data .
docker start irrigation-caddy
```

**Restore, or move to another computer.** Do steps 2 and 3 there, go to the folder with the backup file, then run this. It replaces what is there:

```sh
docker stop irrigation-caddy
docker run --rm -v irrigation-caddy_irrigation-data:/data -v "${PWD}:/backup" alpine sh -c "rm -rf /data/* && tar xzf /backup/irrigation-backup.tar.gz -C /data"
docker start irrigation-caddy
```

**Remove it.** The last line deletes your settings and history for good.

```sh
docker rm -f irrigation-caddy
docker volume rm irrigation-caddy_irrigation-data
```

## If something goes wrong

| What you see | What to do |
| --- | --- |
| `Cannot connect to the Docker daemon`, or `error during connect` | Docker isn't running. Open Docker Desktop and wait until it has started. |
| `permission denied` with Docker on Linux | Log out and in again after step 2, or put `sudo` before the command. |
| `port is already allocated` | Something else uses port 8080. Run `docker rm -f irrigation-caddy`, then start again with `-p 8081:8080` and open port 8081. In way B, change `"8080:8080"` in `compose.yaml`. |
| `The container name "/irrigation-caddy" is already in use` | It is already installed. Run `docker rm -f irrigation-caddy`, then start it again. Your data stays. |
| The page doesn't open | Wait half a minute, then run `docker ps`. It should list `irrigation-caddy` as *healthy*. If not, run `docker logs irrigation-caddy` to see why. |
| It opens on the computer but not on the phone | Check that both are on the same network, not a guest Wi-Fi, and that the address starts with `http://`. On Windows, allow Docker Desktop through the firewall. |
| The controller isn't found | Open its address in a browser on the computer that runs the app. If its own page doesn't appear there, the address is wrong or the controller is offline. |
| The app asks you to set it up again after an update | See the next section. Your data is probably in an older volume. |
| Way B stops with `MSB1009: Project file does not exist` | Your copy of the code is from before the app was rewritten. Clone it again into a new, empty folder. If its data matters, see the next section too. |
| You forgot your password | Someone else with an account can remove yours and add it again, in Settings under People. |

Still stuck? [Open an issue](https://github.com/jasonturner26/irrigation-caddy/issues) with what you did and what
`docker logs irrigation-caddy` says. Remove anything private first.

### If you installed it before version 0.8.1

Way B used to name the data after the folder it was in. If your folder was called `irrigation-caddy`, nothing changes. Otherwise,
copy your data over once:

1. Run `docker ps`. If an older copy is listed under another name, run `docker rm -f` followed by that name.
2. Run `docker volume ls` and find the older name that ends in `_irrigation-data`.
3. Start the new version as in step 3, but don't set it up.
4. Run this, with that older name in place of `OLD-NAME`:

```sh
docker stop irrigation-caddy
docker run --rm -v OLD-NAME:/from:ro -v irrigation-caddy_irrigation-data:/to alpine sh -c "rm -rf /to/* && cp -a /from/. /to/"
docker start irrigation-caddy
```

The older volume is left as it was.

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

Every pull request is tested, and its Docker image is built and started on both Intel/AMD and ARM. How versions reach
Docker Hub is in [docs/releasing.md](docs/releasing.md).

How the Irrigation Caddy behaves is described in
[docs/irrigation-caddy-protocol.md](docs/irrigation-caddy-protocol.md). To use the simulator in Docker, set the environment
variable `Simulator=true`.

MIT licence. Not affiliated with the maker of the Irrigation Caddy.

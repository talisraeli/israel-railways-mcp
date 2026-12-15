<div align="center">

# 🚆 Israel Railways MCP

**Ask Claude about Israel Railways trains in plain language.**
A read-only MCP server for timetables, live delays, platforms, service updates, station details and fares, in English, Hebrew, Russian or Arabic.

![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)
![C# 15](https://img.shields.io/badge/C%23-15-239120?logo=csharp&logoColor=white)
![MCP](https://img.shields.io/badge/MCP-server-black)
![Read-only](https://img.shields.io/badge/rail%20data-read--only-blue)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-green)](LICENSE)

[Tools](#-tools) · [Run locally](#-1-run-it-locally) · [Claude Desktop and Claude Code](#-2-use-it-on-your-own-computer) · [Deploy](#-3-deploy-to-azure-container-apps) · [Add to Claude](#-4-add-it-to-claude) · [Credits](#-credits-and-license)

</div>

---

## ✨ What it does

A small ASP.NET Core MCP server (C#, .NET 11, official `ModelContextProtocol.AspNetCore` SDK) that lets Claude **read** Israel Railways data. It never buys tickets or changes anything, and it needs no account, key or password.

The data comes from [Better Rail](https://github.com/better-rail)'s public API, the same one the Better Rail app, widgets and website call. It passes Israel Railways' own timetable through, with live delays, platform changes and cancellations where Israel Railways publishes them.

> 💬 *"When's the next train from Savidor to Haifa?"* · *"I need to be in Be'er Sheva by 9 tomorrow, which train?"* · *"Are there works at HaHagana this week?"* · *"How much is a monthly pass from Modi'in to Tel Aviv with a student discount?"*

```text
 Claude ──MCP──▶ Israel Railways MCP ──HTTPS──▶ api.better-rail.co.il ──▶ Israel Railways
```

### 🧰 Tools

| Tool | What it returns | Better Rail API call |
|---|---|---|
| `search_stations` | Stations matching a name, best first, with their ids. Takes English, Hebrew, Russian, Arabic, nicknames (`ארלוזרוב`, `נתבג`) and Hebrew typed on an English keyboard (`vakuo` for `השלום`) | none (built-in station list) |
| `list_stations` | Every station with its id | none |
| `find_trains` | Journeys between two stations: times, duration, changes and waits, train numbers, platforms, live delays, cancellations, where each train ends. Next trains after a time, or the last ones arriving by it (`arriveBy`), optionally via a station. If nothing fits that day (Shabbat, holidays) it looks up to 3 days ahead, or back with `arriveBy`, and says so | `POST rail-api/rjpa/api/v1/timetable/searchTrainForMobile` |
| `get_service_updates` | Current works, timetable changes, closures and disruptions, optionally only those that affect given stations | `GET rail-api/common/api/v1/railupdates/` |
| `get_station_info` | One station's entrances with addresses and opening hours, services, parking, elevators out of service, closures and its own updates | `GET rail-api/common/api/v1/Stations/GetStationInformation` |
| `get_fare` | Single ride, daily and monthly pass prices in shekels, and the discounted prices for a profile | `GET fares`, `GET fares/profiles` |
| `list_fare_profiles` | Discount profiles (students, seniors, soldiers and others) and what each takes off | `GET fares/profiles` |

Stations can be given by id (e.g. `3700`) or by name in any of the four languages. When a name fits more than one station (say `haifa`), the tool answers with the candidates instead of guessing.

> 🕒 Every time is Israel local time, e.g. `2026-12-15 08:10`. Hebrew names stay readable.

---

## 🚀 1. Run it locally

You need the .NET 11 SDK or newer (the project targets `net11.0`).

```bash
dotnet test IsraelRailMcp.slnx
dotnet run --project src -- --urls http://localhost:5000
```

The MCP endpoint is `http://localhost:5000/mcp` (Streamable HTTP, stateless) and `http://localhost:5000/health` answers `"ok"`. Try it with the MCP Inspector:

```bash
npx @modelcontextprotocol/inspector
```

Choose transport **Streamable HTTP**, URL `http://localhost:5000/mcp`, and call `find_trains` with `from: savidor`, `to: haifa center`.

### ⚙️ Configuration

| Setting | Env var | Notes |
|---|---|---|
| `BetterRail:BaseUrl` | `BetterRail__BaseUrl` | Default `https://api.better-rail.co.il/api/v1` |
| `BetterRail:UserAgent` | `BetterRail__UserAgent` | Default `israel-railways-mcp/1.0`. The API turns away requests without one |
| `BetterRail:TimeoutSeconds` | `BetterRail__TimeoutSeconds` | Default `30` |

Nothing here is secret.

---

## 💻 2. Use it on your own computer

For Claude Desktop or Claude Code you don't need a server at all: run it over stdio.

```bash
dotnet publish src -c Release -o ~/israel-railways-mcp
```

**Claude Code:**

```bash
claude mcp add israel-railways -- dotnet ~/israel-railways-mcp/IsraelRailMcp.dll --stdio
```

**Claude Desktop** (`claude_desktop_config.json`, use the full path):

```json
{
  "mcpServers": {
    "israel-railways": {
      "command": "dotnet",
      "args": ["/Users/you/israel-railways-mcp/IsraelRailMcp.dll", "--stdio"]
    }
  }
}
```

In stdio mode the MCP messages go over stdout and the logs go to stderr.

---

## ☁️ 3. Deploy to Azure Container Apps

To use it from Claude on the web or on your phone, the server needs a public `https` address. Container Apps gives you one, scales to zero, and its free monthly grant easily covers one person's use.

### 🔁 One-time setup, then every push to main deploys

A setup script does the whole setup once. Run it from the repository root with `az` and `gh` signed in, in PowerShell 7 or bash:

```powershell
az login
gh auth login
./scripts/azure-setup.ps1
```

```bash
./scripts/azure-setup.sh
```

It puts everything in its own resource group, `israel-railways-mcp-rg`, so it shares nothing with [technion-mcp](https://github.com/talisraeli/technion-mcp) and can be deleted in one step. It:

1. Creates the resource group and a Container Apps environment. At this size the free grant covers it.
2. Creates the `israel-railways-mcp` container app with public HTTPS ingress, starting from a sample image, and sizes it to 0.25 CPU and 0.5 GiB memory (the smallest Container Apps size).
3. Creates the `israel-railways-mcp-github` app registration and trusts pushes to `main` of this repo through OpenID Connect, so GitHub stores no Azure password. It's its own identity, so this repo can only deploy this app.
4. Gives that identity `Contributor` on this app only.
5. Sets the repository's secrets (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`) and variables (`AZURE_CONTAINER_APP`, `AZURE_RESOURCE_GROUP`).

Running it again is safe: it skips whatever already exists. To use other names, pass them as parameters, for example `./scripts/azure-setup.ps1 -ResourceGroup my-rg -App my-app` (also `-Location`, `-EnvironmentName`, `-GhIdentity`, `-Repo`, `-Cpu`, `-Memory`), or set `RG`, `APP`, `LOCATION`, `ENV_NAME`, `GH_IDENTITY`, `REPO`, `CPU` and `MEMORY` for the bash script. If you change the size, change it in the deploy step of `ci.yml` too.

From then on, the `deploy` job in `.github/workflows/ci.yml` runs after build, tests and the image build pass on `main`: it pushes the image to GitHub Container Registry (`ghcr.io`), points the container app at it and checks `/health`. To deploy without a new commit, run the workflow by hand: `gh workflow run CI --ref main`.

> [!IMPORTANT]
> A new `ghcr.io` package is private, so Azure can't pull it and the first deploy fails. Open the package's **Package settings**, change its visibility to **Public**, and run `gh run rerun --failed`.

If the app used to pull from Azure Container Registry, take that registry off the app before the first `ghcr.io` deploy, so Azure doesn't keep trying to sign in to it. Running the setup script again does this for you, or by hand:

```bash
az containerapp registry list -n israel-railways-mcp -g israel-railways-mcp-rg -o table
az containerapp registry remove -n israel-railways-mcp -g israel-railways-mcp-rg --server YOUR_ACR.azurecr.io
```

The deploy starts the update without waiting for Azure, then waits up to 10 minutes for a ready revision that runs the new image. If none comes, it fails and prints the app's revisions and registries.

Check it: `curl https://YOUR_FQDN/health` should print `"ok"`, and then call `find_trains` once from the Inspector. If timetable calls answer with a web page instead of data, the rail API is turning away that region; run it from your own computer (section 2) instead.

> [!NOTE]
> The endpoint has no access key, because everything it serves is public timetable data. Anyone who finds the address can use it, so keep the address to yourself if you don't want to share your Azure quota.

Any Docker host works too: `docker build -t israel-railways-mcp . && docker run -p 8080:8080 israel-railways-mcp`.

---

## 🤖 4. Add it to Claude

1. In Claude, open **Settings > Plugins** (or **Connections**, or **Connectors** on claude.ai) and choose **Add custom connector**.
2. Name: `Israel Railways`.
3. URL: `https://YOUR_FQDN/mcp`
4. Leave the OAuth fields empty and save.

Then ask something like "next train from Tel Aviv University to the airport?" or "is the Haifa line running normally today?".

---

## 🗂️ Project layout

```
src/
  Program.cs                      DI, MCP over stateless Streamable HTTP, or stdio with --stdio
  IsraelTime.cs                   Israel's clock (the rail API speaks Israel local time)
  BetterRail/BetterRailClient.cs  the Better Rail API calls, one retry on 5xx, error mapping
  Stations/StationCatalog.cs      station list and forgiving name search
  Data/stations.json              69 stations in 4 languages, from Better Rail's stations package
  Tools/RailTools.cs              the seven MCP tools
  Tools/ToolRunner.cs             turns failures into a readable error field
  Tools/Json.cs                   loose JSON reading, compact JSON writing, HTML to text
tests/IsraelRailMcp.Tests/        NUnit tests against a fake API (no network)
scripts/azure-setup.ps1           one-time Azure setup for the CI deploy job (PowerShell 7)
scripts/azure-setup.sh            the same setup for bash
Dockerfile
```

---

## 📜 Credits and license

Built on the work of [Better Rail](https://github.com/better-rail) by Guy Tepper and contributors:

- The API paths, request bodies and response shapes follow [better-rail/app](https://github.com/better-rail/app) (`apps/api`, `apps/mobile/src/services/api`, `apps/web/src/lib/api`) and [better-rail/server](https://github.com/better-rail/server).
- `src/Data/stations.json` is converted from `packages/stations` in [better-rail/app](https://github.com/better-rail/app).

Better Rail is licensed under the GNU AGPL-3.0, and so is this project: see [LICENSE](LICENSE). If you run a changed version for other people to use over a network, offer them its source code. This project is not affiliated with Israel Railways or Better Rail, and timetables can change: check Israel Railways before you travel.

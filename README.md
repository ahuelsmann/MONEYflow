# MONEYflow

**MONEYflow** (`sentimentx.dev`) ist ein 24/7 laufendes, automatisiertes Handelssystem für hochliquide US-Aktien und Sektor-ETFs über die **Alpaca Trading API** (Paper Trading, Long-Only zum Start). Das System wertet Finanznachrichten, Pflichtmitteilungen (SEC EDGAR) und kuratierte Social-Media-Quellen in Echtzeit aus, um **Event-Driven Post-News-Drift** zu handeln und sich täglich am **SPY-Buy-and-Hold-Benchmark** zu messen.

> **Status:** Phase 4 (Paper Execution & Kill-Switch bereit; Shadow-Modus standardmäßig aktiv) — strikter **Paper-Trading- & Long-Only-Modus** (`https://paper-api.alpaca.markets`, `ALPACA_TRADING_ENABLED=false` als sicherer Default). Die vollständige technische Spezifikation liegt in [`specs/`](./specs/) und [`AGENTS.md`](./AGENTS.md); Architekturentscheidungen (inkl. [.NET-10-LTS- vs. .NET-11-Evaluation](./docs/adr/ADR-008-dotnet11-csharp15-unions-evaluation.md)) in [`docs/adr/`](./docs/adr/).

---

## Architektur im Überblick

MONEYflow kombiniert eine latenzkritische **C++20/23-Engine** für das Rausch-Filtering mit einem **ASP.NET Core / .NET-10-Host** für Orchestrierung, Decision-Swarm, deterministisches Risikomanagement, Execution und Web-Dashboard. Beide Prozesse sind über einen **Unix Domain Socket** (`/run/moneyflow/native.sock` auf `tmpfs`) sauber isoliert.

```text
[Alpaca News WS / SEC EDGAR / X Allowlist]
                  │
                  ▼
      MONEYflow.Ingestion (.NET 10)
                  │  Unix Domain Socket (tmpfs)
                  ▼
     moneyflow-native (C++20/23 Fast-Path)
     HTML-Stripping · SHA-256 Dedup · ONNX-FinBERT (< 30 ms)
                  │  passToDecisionSwarm == true
                  ▼
     MONEYflow.DecisionSwarm (.NET 10)
     FactAnalyst → [Bull | Bear | SoftRisk] → JudgeAgent
                  │  TradeProposal (JSON)
                  ▼
     MONEYflow.Risk (.NET 10 — 0 % KI, 13 harte Regeln, < 1 ms)
                  │  Approved + deterministische ClientOrderId
                  ▼
     MONEYflow.Execution (Alpaca Paper API — Bracket-Orders)
                  │
                  ▼
     PostgreSQL 17 (Audit-Trail & SPY-Benchmark) + React Dashboard
```

### Kernprinzipien & Sicherheitsregeln

- **Zweistufiges Risikomodell:** Stufe 1 (`SoftRiskAgent`) bewertet Kontext, Widersprüche und anstehende Earnings/Makro-Events; Stufe 2 (`MONEYflow.Risk`) prüft 13 deterministische Regeln (**0 % KI**, 100 % Branch-Coverage) direkt vor jeder Order.
- **Fail-Closed:** Fällt `moneyflow-native` oder ein Agent im Decision-Swarm aus, werden keine Trades ausgelöst (`HOLD`).
- **Long-Only & No-Margin zum Start:** Leerverkäufe sind auf Konto- und Risk-Ebene deaktiviert (`AllowShorting = false`); Position Sizing basiert strikt auf ganzen Aktien für Alpaca-Bracket-Orders (Stop-Loss & Take-Profit).
- **Prompt-Injection-Schutz:** Alle externen Markt- und Social-Texte werden zwingend in `<untrusted_content>`-Tags gekapselt.
- **Privater Betrieb:** Das React-Dashboard bindet ausschließlich an `127.0.0.1:8080` (Zugriff über Tailscale oder SSH-Tunnel).

---

## Tech-Stack

| Komponente | Technologie |
| --- | --- |
| **Zielplattform** | Headless Linux (Debian 13 / Ubuntu 24.04 LTS, x86_64) |
| **Fast-Path Engine** | C++20/23, CMake, GoogleTest, ONNX Runtime (FinBERT `INT8`) |
| **Core & Orchestrierung** | .NET 10 (C#), ASP.NET Core, SignalR, EF Core / Npgsql |
| **IPC** | Unix Domain Socket (`AF_UNIX`, 4-Byte Little-Endian Framing, `tmpfs`) |
| **Datenbank** | PostgreSQL 17 (Append-Only Audit-Trail) |
| **Frontend** | React + TypeScript (Dashboard & Kill-Switch) |
| **Broker & Marktdaten** | Alpaca Paper Trading API (`v1beta1/news`, `v2/iex`, Basic Plan), Alpaca CLI (Ops/Diagnose) |
| **Optionale Feeds** | SEC EDGAR (8-K), X API v2 Filtered Stream (`SentiX2026`), Earnings-/Makro-Kalender (Finnhub / RSS) |
| **Deployment** | Docker Compose (Single-Instance) auf netcup RS 1000 G12.5 (Manassas, VA) |

---

## Projektstruktur (Zielbild nach Phase 1)

```text
MONEYflow/
├── AGENTS.md              # Multi-Agenten-Regeln & No-PR-Policy
├── MONEYflow.slnx            # .NET 10 Solution
├── docker-compose.yml     # PostgreSQL 17 + moneyflow-native + moneyflow-host
├── .env.example           # Vorlage für API-Keys & Secrets
├── config/universe.json   # Watchlist, Sektor-ETFs & Social-Allowlist
├── specs/                 # Technische Verträge (001–008)
├── src/
│   ├── native/            # C++20/23 Fast-Path Daemon + GoogleTest
│   ├── dotnet/            # Domain, Ingestion, NativeBridge, DecisionSwarm, Risk, Execution, Infra, Host
│   └── web/               # React + TypeScript Dashboard
├── tests/                 # Risk-, DecisionSwarm- & IPC-Integrationstests
└── deploy/                # Linux-Dockerfiles (native & host)
```

---

## Build, Test & Start (Linux)

```bash
# 1. Konfiguration anlegen (Secrets niemals committen)
cp .env.example .env

# 2. C++20/23 Fast-Path bauen & testen
cmake -S src/native -B build/native -DCMAKE_BUILD_TYPE=Release
cmake --build build/native -j
ctest --test-dir build/native --output-on-failure

# 3. .NET 10 Solution bauen & testen
# Hinweis: `Nucleora.Configuration` liegt auf GitHub Packages (`read:packages` PAT via `GITHUB_TOKEN`, mit Package Source Mapping für CPM).
# `%GITHUB_TOKEN%` wird von NuGet aus der Prozess-Umgebung aufgelöst (kein Klartext-Token auf Disk).
NUGET_CFG=$(mktemp)
trap 'rm -f "$NUGET_CFG"' EXIT
cat <<'EOF' > "$NUGET_CFG"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="github-ahuelsmann" value="https://nuget.pkg.github.com/ahuelsmann/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
    <packageSource key="github-ahuelsmann"><package pattern="Nucleora.*" /></packageSource>
  </packageSourceMapping>
  <packageSourceCredentials>
    <github-ahuelsmann>
      <add key="Username" value="x-access-token" />
      <add key="ClearTextPassword" value="%GITHUB_TOKEN%" />
    </github-ahuelsmann>
  </packageSourceCredentials>
</configuration>
EOF
dotnet restore MONEYflow.slnx --configfile "$NUGET_CFG"
dotnet build MONEYflow.slnx -c Release --no-restore
dotnet test MONEYflow.slnx -c Release --no-build

# 4. Web-Dashboard bauen
npm --prefix src/web ci && npm --prefix src/web run build

# 5. Container-Stack starten (Single-Instance; benötigt `GITHUB_TOKEN` mit `read:packages` für den Host-Build)
GITHUB_TOKEN="$GITHUB_TOKEN" docker compose up -d --build
```

---

## Dashboard-Zugriff über SSH-Tunnel (http://localhost:18080/)

`moneyflow-host` exponiert das Shadow Dashboard niemals öffentlich im Internet: Der Container bindet auf dem Linux-Server strikt an `127.0.0.1:8080`, und `UFW` blockiert jeden externen Zugriff auf Port `8080` (lediglich `22/tcp` für SSH mit Ed25519-Schlüssel ist geöffnet).

1. **Lokale SSH-Konfiguration (`~/.ssh/config`):**
   ```sshconfig
   Host moneyflow-us
       HostName <SERVER_IP>
       # Login bleibt `sentix`, bis die optionale Umbenennung (siehe Cutover) erfolgt ist; danach `User moneyflow`.
       User sentix
       IdentityFile ~/.ssh/id_ed25519
       LocalForward 18080 127.0.0.1:8080
   ```
2. **Tunnel starten:**
   ```bash
   ssh -N moneyflow-us
   ```
3. **Ablauf beim Öffnen von `http://localhost:18080/` im Browser (4 Schritte):**
   1. **Browser → `127.0.0.1:18080`:** Der lokale Browser sendet HTTP-Anfragen (inkl. `X-MONEYflow-Confirm` & Loopback-`Origin` bei Kill-Switch-Aktionen) ausschließlich an den lokalen Port `18080`.
   2. **`127.0.0.1:18080` → lokaler SSH-Client:** Der laufende `ssh -N moneyflow-us`-Prozess nimmt die Verbindung lokal entgegen.
   3. **Lokaler SSH-Client → verschlüsselter Port-22-Tunnel:** Der Datenstrom wird Ed25519-authentifiziert und Ende-zu-Ende-verschlüsselt über Port `22/tcp` an `moneyflow-us` übertragen.
   4. **`127.0.0.1:8080` auf `moneyflow-us` → `moneyflow-host`:** Der SSH-Daemon auf dem Server leitet die Anfrage intern über Loopback (`127.0.0.1:8080`) direkt an den `moneyflow-host`-Container weiter.

---

## Cutover SentiX → MONEYflow (US-Server, einmalig)

Seit Issue #2 heißen Repository, Container, Datenbank, Socket und Umgebungsvariablen durchgängig `MONEYflow` / `moneyflow`. Der Compose-Projektname ist fest auf `name: moneyflow` gesetzt, daher legt der neue Stack ein **neues** Volume `moneyflow_pgdata` an. Die Daten werden per Dump übernommen, und das alte Volume `sentix_pgdata` bleibt bis zur Abnahme als Rollback erhalten. Der bestehende X-Stream-Rule-Tag `sentix-allowlist` der weiter genutzten X-App `SentiX2026` wird beim ersten Start automatisch durch `moneyflow-allowlist` ersetzt.

Alle Schritte laufen als `root` (`sudo -i`) und brechen beim ersten Fehler ab:

```bash
set -euo pipefail
install -d -m 700 /root/moneyflow-cutover

# 1. Rollback-Stand sichern, dann ALLE Writer stoppen (Host + Native), nur sentix-db bleibt oben
cd /opt/sentix
git rev-parse HEAD > /root/moneyflow-cutover/sentix.sha
cp -p .env /root/moneyflow-cutover/sentix.env
systemctl disable --now sentix.service
docker compose -p sentix down                       # KEIN `-v`, Volume sentix_pgdata bleibt erhalten
docker compose -p sentix up -d sentix-db            # ausschließlich die Datenbank, keine Writer
# Echte SQL-Abfrage über TCP (-h 127.0.0.1) statt pg_isready: der temporäre Init-Server des Postgres-Images lauscht
# nur auf dem Unix-Socket und kann so keine vorzeitige Bereitschaft melden
for i in $(seq 1 30); do docker compose -p sentix exec -T sentix-db psql -h 127.0.0.1 -U sentix -d sentix -c 'SELECT 1' >/dev/null 2>&1 && break; sleep 2; done
docker compose -p sentix exec -T sentix-db psql -h 127.0.0.1 -U sentix -d sentix -c 'SELECT 1' >/dev/null

# 2. Konsistenten Dump ziehen (keine Writer aktiv) und Alt-Stack vollständig stoppen
docker compose -p sentix exec -T sentix-db pg_dump -U sentix -d sentix -Fc > /root/moneyflow-cutover/sentix.dump
test -s /root/moneyflow-cutover/sentix.dump
docker compose -p sentix down                       # KEIN `-v`

# 3. Verzeichnis umziehen und Übergangs-Symlink setzen
mv /opt/sentix /opt/moneyflow && ln -s /opt/moneyflow /opt/sentix
cd /opt/moneyflow
git remote set-url origin https://github.com/ahuelsmann/MONEYflow.git && git pull --ff-only origin main

# 4. .env migrieren (SENTIX_* -> MONEYFLOW_*)
sed -i 's/^SENTIX_/MONEYFLOW_/' .env

# 5. Neue DB starten, auf TCP-Bereitschaft warten (siehe Schritt 1) und Dump atomar einspielen
docker compose up -d moneyflow-db
for i in $(seq 1 30); do docker compose exec -T moneyflow-db psql -h 127.0.0.1 -U moneyflow -d moneyflow -c 'SELECT 1' >/dev/null 2>&1 && break; sleep 2; done
docker compose exec -T moneyflow-db psql -h 127.0.0.1 -U moneyflow -d moneyflow -c 'SELECT 1' >/dev/null
docker compose exec -T moneyflow-db pg_restore -U moneyflow -d moneyflow --no-owner --role=moneyflow \
  --exit-on-error --single-transaction < /root/moneyflow-cutover/sentix.dump

# 6. systemd-Unit umstellen und NUR nach erfolgreichem Restore aktivieren (set -e bricht sonst vorher ab)
sed 's#/opt/sentix#/opt/moneyflow#g' /etc/systemd/system/sentix.service > /etc/systemd/system/moneyflow.service
systemctl daemon-reload && systemctl enable --now moneyflow.service

# 7. Verifikation (Host-Health liegt auf /health, nicht /api/health)
systemctl is-active moneyflow.service
docker compose ps
# Erst bereit, wenn BEIDE Flags true sind; Polling nach 60 s abbrechen (danach Fehlerausgabe)
timeout 60 bash -c '
  until curl -fsS --max-time 3 http://127.0.0.1:8080/health > /root/moneyflow-cutover/health.json \
    && grep -q "\"nativeScorerReady\":true" /root/moneyflow-cutover/health.json \
    && grep -q "\"databaseReachable\":true" /root/moneyflow-cutover/health.json; do
    sleep 2
  done
' || { echo "MONEYflow /health nicht vollständig bereit:" >&2; cat /root/moneyflow-cutover/health.json >&2 || true; exit 1; }
```

Nach erfolgreicher Abnahme werden `docker volume rm sentix_pgdata`, `rm /opt/sentix /etc/systemd/system/sentix.service` (Symlink ohne abschließenden `/`) und `/root/moneyflow-cutover` entfernt.

**Rollback** (solange `sentix_pgdata` und `/root/moneyflow-cutover` noch existieren, als `root`):

```bash
set -euo pipefail
systemctl disable --now moneyflow.service || true   # Unit existiert nicht, falls der Cutover vor Schritt 6 abbrach
cd /
if [ -d /opt/moneyflow ] && [ ! -L /opt/moneyflow ]; then
  # Cutover kam bis Schritt 3: neuen Stack stoppen und Verzeichnis zurück umziehen
  (cd /opt/moneyflow && docker compose down)        # KEIN `-v`
  if [ -L /opt/sentix ]; then
    rm /opt/sentix                                  # zuerst den Übergangs-Symlink entfernen
  elif [ -e /opt/sentix ]; then
    echo "/opt/sentix existiert und ist kein Symlink - Abbruch, sonst landet /opt/moneyflow darin" >&2; exit 1
  fi
  mv /opt/moneyflow /opt/sentix
fi
# Bei Abbruch vor dem `mv` in Schritt 3 ist /opt/sentix noch das Original; es folgen nur Checkout, .env und Unit
cd /opt/sentix
git remote set-url origin https://github.com/ahuelsmann/SentiX.git
git checkout "$(cat /root/moneyflow-cutover/sentix.sha)"
cp -p /root/moneyflow-cutover/sentix.env .env       # SENTIX_*-Schlüssel wiederherstellen
docker compose -p sentix down                       # ggf. noch laufende sentix-db aus Schritt 1/2, KEIN `-v`
rm -f /etc/systemd/system/moneyflow.service

# Lief die MONEYflow-X-Ingestion bereits, existiert in der X-App `SentiX2026` nur noch die Rule
# `moneyflow-allowlist`. SentiX verweigert fremde Tags fail-closed, daher die Rule VOR dem Start löschen;
# SentiX legt `sentix-allowlist` beim ersten Start selbst neu an. Ohne X-Token entfällt der Schritt.
X_BEARER_TOKEN="$(sed -n 's/^X_BEARER_TOKEN=//p' .env)"
if [ -n "$X_BEARER_TOKEN" ]; then
  RULES=https://api.x.com/2/tweets/search/stream/rules
  ids="$(curl -fsS -H "Authorization: Bearer $X_BEARER_TOKEN" "$RULES" | python3 -c \
    'import json,sys; print(" ".join(r["id"] for r in json.load(sys.stdin).get("data", []) if r.get("tag") == "moneyflow-allowlist"))')"
  for id in $ids; do
    # X meldet Teilfehler mit HTTP 200 und einem `errors`-Array, daher die Antwort explizit fail-closed prüfen
    curl -fsS -X POST -H "Authorization: Bearer $X_BEARER_TOKEN" -H 'Content-Type: application/json' \
      -d "{\"delete\":{\"ids\":[\"$id\"]}}" "$RULES" | python3 -c \
      'import json,sys; r=json.load(sys.stdin); print(json.dumps(r)); sys.exit(1 if r.get("errors") else 0)'
  done
fi

systemctl daemon-reload && systemctl enable --now sentix.service
```

Das unveränderte `sentix_pgdata` ist danach sofort wieder aktiv.

Optional werden auch der Server-Login `sentix` und der SSH-Alias `sentix-us` in `moneyflow` / `moneyflow-us` umbenannt (`usermod -l moneyflow -d /home/moneyflow -m sentix` aus einer separaten Root-Session, dazu `groupmod -n moneyflow sentix`). Erst danach wird in `~/.ssh/config` `User sentix` durch `User moneyflow` ersetzt und das Windows-Terminal-Profil `MONEYflow US (SSH)` angepasst.

---

## Phasenplan & Workflow

- **Phase 1 (Abgeschlossen):** Bootstrap, CI, PostgreSQL-Schema, C++ IPC-Daemon (HTML-Stripping + Mock-Scorer), Hard-Risk-Manager (100 % Coverage, Long-Only), NativeBridge & Alpaca News Collector.
- **Phase 2 (Abgeschlossen):** Lokales ONNX-FinBERT (`INT8`), SEC-EDGAR- & X-Filtered-Stream-Adapter, Earnings-/Makro-Kalender-Sync (`scheduled_events`).
- **Phase 3 (Abgeschlossen):** Decision-Swarm-Orchestrierung, Debatten-Persistenz & React-Dashboard im Shadow-Mode.
- **Phase 4 (Aktuell — Paper Execution & Kill-Switch bereit; Shadow-Modus standardmäßig aktiv):** Alpaca Paper Execution (Bracket-Orders auf `paper-api.alpaca.markets`), persistenter PostgreSQL-Kill-Switch, Shadow Dashboard (inkl. Orders-Audit & Versionsanzeige) und 4–8 Wochen Live-Paper-Test gegen SPY.

**Git-Workflow:** Dieses Repository arbeitet strikt ohne GitHub Pull Requests (**No-PR-Policy**). Parallele Feature-Branches werden lokal geprüft, per `git merge --no-ff` in `main` integriert und direkt gepusht. Details siehe [`AGENTS.md`](./AGENTS.md).

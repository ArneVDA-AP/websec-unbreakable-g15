# Aanvaarde bevindingen

Bevindingen uit de eerste runs van de pipeline op de ongewijzigde starter app, die we bewust nu niet oplossen. Een bevinding die later hersteld is, blijft staan met de vermelding "hersteld". Per bevinding: de tool, of het een echt probleem of een false positive is, en waarom dat nu kan. De bevindingen staan als uitzondering in `.gitleaksignore`, `.trivyignore` en (voor CodeQL) als "Won't fix" in het Security-tabblad van GitHub.

## 1. Databankwachtwoord in de code (Gitleaks)

- **Waar:** `docker-compose.yml` (regel 7 en 17) en `app/appsettings.json` (regel 11), in de eerste commit en twee latere commits op `dev`.
- **Oordeel:** echt probleem. Een wachtwoord hoort niet in een publieke repository.
- **Waarom kan het nu:** de waarde is het seedwachtwoord uit de publieke template van de lector en was dus al publiek. De databank publiceert geen poort, ze is alleen bereikbaar in het Docker-netwerk van de app. Vanaf de uitrol gebruikt de pipeline een nieuw wachtwoord uit GitHub Secrets, zodat de waarde in de history nergens meer geldig is. In opdracht 6 verhuist het geheim naar OpenBao.

## 2. API key in `app/appsettings.json` (Gitleaks)

- **Waar:** `app/appsettings.json`, regel 15 (`Notifications:ApiKey`).
- **Oordeel:** false positive. De string ziet eruit als een key, maar het endpoint staat op het domein `push.unbreakable.example`. Het topniveaudomein `.example` is gereserveerd en bestaat niet, dus de key werkt bij geen enkele dienst.
- **Waarom kan het nu:** er is geen echt geheim dat kan lekken. Krijgt de app ooit een echte notificatiedienst, dan komt die key in een secret store en niet in de code.

## 3. SQL injection in de zoekfunctie (CodeQL): hersteld in opdracht 4

- **Waar:** `app/Program.cs`, `/api/messages/search`. CodeQL-regel "SQL query built from user-controlled sources": de zoekterm werd in een SQL-string geplakt die naar `FromSqlRaw` ging.
- **Oordeel:** echt probleem. Lokaal aangetoond: met een injectie las een gebruiker ook berichten die niet voor hem bedoeld waren.
- **Waarom niet langer aanvaard:** sinds opdracht 4 staan de ID's die de PDP toelaat in deze query. Een injectie zou het filter van de PDP wegschrijven en de autorisatie omzeilen. Het zoeken gebruikt nu `EF.Functions.ILike` met een parameter. De "Won't fix" in het Security-tabblad vervalt.

## 4. CVE-2024-21907 in Newtonsoft.Json 12.0.1 (Trivy)

- **Waar:** `app/Unbreakable.csproj`, rechtstreekse dependency `Newtonsoft.Json` 12.0.1. Ernst High (CVSS 7.5): denial of service via diep geneste JSON. Opgelost in 13.0.1.
- **Oordeel:** echt probleem in de bibliotheek.
- **Waarom kan het nu:** de app gebruikt de bibliotheek alleen om in `/api/messages/export` een lijst berichten te serialiseren. Dat zijn platte objecten met vaste velden, dus een aanvaller kan geen diep geneste structuur aanleveren. Dat is een inschatting uit de code, niet getest. De uitzondering vervalt op 31 december 2026. Een upgrade naar 13.0.1 overwegen we, na opdracht 2.

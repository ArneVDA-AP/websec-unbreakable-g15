#!/usr/bin/env bash
set -u

BASE="${BASE:-http://localhost:8080}"
PAUSE="${PAUSE:-0}"

if [ -z "${ANNA:-}" ] || [ -z "${BRAM:-}" ]; then
    echo "Zet eerst de tokens in de variabelen ANNA en BRAM."
    exit 1
fi

OK=0
FOUT=0
BODY_FILE="$(mktemp)"
trap 'rm -f "$BODY_FILE"' EXIT

call() {
    local method="$1" path="$2" token="$3" data="${4:-}"
    local args=(-s -o "$BODY_FILE" -w "%{http_code}" -X "$method")
    if [ -n "$token" ]; then
        args+=(-H "Authorization: Bearer $token")
    fi
    if [ -n "$data" ]; then
        args+=(-H "Content-Type: application/json" --data "$data")
    fi
    CODE="$(curl "${args[@]}" "$BASE$path")"
    BODY="$(cat "$BODY_FILE")"
    sleep "$PAUSE"
}

verwacht() {
    local description="$1" expected="$2"
    if [ "$CODE" = "$expected" ]; then
        OK=$((OK + 1))
        printf 'OK    %-62s %s\n' "$description" "$CODE"
    else
        FOUT=$((FOUT + 1))
        printf 'FOUT  %-62s %s (verwacht %s)\n' "$description" "$CODE" "$expected"
    fi
}

bevat() {
    local description="$1" needle="$2" should="$3"
    local found="nee"
    if printf '%s' "$BODY" | grep -q -- "$needle"; then
        found="ja"
    fi
    if [ "$found" = "$should" ]; then
        OK=$((OK + 1))
        printf 'OK    %-62s %s\n' "$description" "$found"
    else
        FOUT=$((FOUT + 1))
        printf 'FOUT  %-62s %s (verwacht %s)\n' "$description" "$found" "$should"
    fi
}

sub_van() {
    printf '%s' "$BODY" | grep -o '{[^}]*}' | grep -i "$1" | grep -o '"sub":"[^"]*"' | head -1 | cut -d'"' -f4
}

bericht() {
    printf '{"recipient":"%s","subject":"Versleuteld bericht","body":"SCENARIOTEST","keyLine":9,"mac":"%s"%s}' \
        "$1" "0000000000000000000000000000000000000000000000000000000000000000" "${2:-}"
}

echo "Doel: $BASE, pauze tussen aanvragen: ${PAUSE}s"
echo
echo "1. Wie ben je: de API gelooft alleen een geldig token"

call GET /api/messages ""
verwacht "zonder token" 401

CODE="$(curl -s -o /dev/null -w "%{http_code}" -H "X-User: Anna" "$BASE/api/messages")"
sleep "$PAUSE"
verwacht "enkel de oude header X-User" 401

call GET /api/messages "abc.def.ghi"
verwacht "verzonnen token" 401

LAST="${ANNA: -1}"
if [ "$LAST" = "A" ]; then REPLACEMENT="B"; else REPLACEMENT="A"; fi
call GET /api/messages "${ANNA%?}$REPLACEMENT"
verwacht "token van Anna met gewijzigde handtekening" 401

NONE_HEADER="$(printf '{"alg":"none","typ":"JWT"}' | base64 | tr -d '=\n' | tr '+/' '-_')"
PAYLOAD="$(printf '%s' "$ANNA" | cut -d. -f2)"
call GET /api/messages "$NONE_HEADER.$PAYLOAD."
verwacht "token van Anna met alg none en zonder handtekening" 401

echo
echo "2. Voorbereiding: wie is wie"

call GET /api/users "$ANNA"
verwacht "Anna vraagt de gebruikerslijst op" 200
SUB_ANNA="$(sub_van anna)"
SUB_BRAM="$(sub_van bram)"
if [ -z "$SUB_ANNA" ] || [ -z "$SUB_BRAM" ]; then
    echo "Anna of Bram staat niet in de koppeltabel. Log met beiden een keer in via de browser."
    exit 1
fi

echo
echo "3. Versturen: de afzender komt uit het token"

call POST /api/messages "$ANNA" "$(bericht "$SUB_BRAM")"
verwacht "Anna stuurt een bericht naar Bram" 201
ID1="$(printf '%s' "$BODY" | grep -o '[0-9a-f]\{8\}-[0-9a-f-]\{27\}' | head -1)"

call POST /api/messages "$ANNA" "$(bericht "$SUB_BRAM" ",\"sender\":\"$SUB_BRAM\",\"id\":\"00000000-0000-0000-0000-000000000001\"")"
verwacht "Anna stuurt met vervalste afzender en eigen id" 201
ID2="$(printf '%s' "$BODY" | grep -o '[0-9a-f]\{8\}-[0-9a-f-]\{27\}' | head -1)"

call GET "/api/messages/$ID2" "$BRAM"
verwacht "Bram leest dat tweede bericht" 200
bevat "afzender is Anna, niet de vervalste waarde" "\"sender\":\"$SUB_ANNA\"" ja

call GET /api/messages/00000000-0000-0000-0000-000000000001 "$BRAM"
verwacht "het zelfgekozen id bestaat niet" 403

call POST /api/messages "$ANNA" "$(bericht "auth0|bestaatniet")"
verwacht "bericht naar een onbekende ontvanger" 400

echo
echo "4. Lezen: enkel de ontvanger"

call GET "/api/messages/$ID1" "$BRAM"
verwacht "Bram (ontvanger) leest het bericht" 200

call GET "/api/messages/$ID1" "$ANNA"
verwacht "Anna (afzender) leest haar eigen bericht" 403

call GET /api/messages "$BRAM"
verwacht "inbox van Bram" 200
bevat "het bericht staat in de inbox van Bram" "$ID1" ja

call GET /api/messages "$ANNA"
verwacht "inbox van Anna" 200
bevat "het bericht staat in de inbox van Anna" "$ID1" nee

call GET "/api/messages?from=$(printf '%s' "$SUB_ANNA" | sed 's/|/%7C/')" "$ANNA"
verwacht "Anna filtert haar inbox op zichzelf als afzender" 200
bevat "het filter geeft het bericht niet prijs" "$ID1" nee

call GET /api/messages/export "$ANNA"
verwacht "export van Anna" 200
bevat "het bericht zit in de export van Anna" "$ID1" nee

echo
echo "5. Raden en injecteren"

call GET /api/messages/11111111-2222-3333-4444-555555555555 "$BRAM"
verwacht "Bram vraagt een willekeurig id op" 403

call GET /api/messages/1 "$BRAM"
verwacht "Bram vraagt het oude nummer 1 op" 403

call GET "/api/messages/search?q=%27%20OR%20%271%27%3D%271" "$ANNA"
if [ "$CODE" = "403" ]; then
    verwacht "SQL-injectie in zoeken (door de WAF tegengehouden)" 403
else
    verwacht "SQL-injectie in zoeken" 200
    bevat "de injectie geeft het bericht niet prijs" "$ID1" nee
fi

echo
echo "6. Verwijderen: enkel de afzender"

call DELETE "/api/messages/$ID1" "$BRAM"
verwacht "Bram (ontvanger) verwijdert het bericht" 403

call GET /api/messages/sent "$ANNA"
verwacht "lijst Verzonden van Anna" 200
bevat "het bericht staat in Verzonden van Anna" "$ID1" ja
bevat "Verzonden bevat geen inhoud" "SCENARIOTEST" nee

call DELETE "/api/messages/$ID1" "$ANNA"
verwacht "Anna (afzender) verwijdert het bericht" 204

call GET "/api/messages/$ID1" "$BRAM"
verwacht "Bram leest het verwijderde bericht" 403

call DELETE "/api/messages/$ID2" "$ANNA"
verwacht "opruimen: Anna verwijdert het tweede bericht" 204

echo
echo "Resultaat: $OK in orde, $FOUT fout"
[ "$FOUT" -eq 0 ]

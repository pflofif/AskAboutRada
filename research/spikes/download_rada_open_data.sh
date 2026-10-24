#!/usr/bin/env bash
# Download the Rada open data snapshot used by the spikes into data/rada/ (≈25 MB zipped).
# Layout matches what research/spikes/alignment.py expects.
set -euo pipefail

R="${1:-data/rada}"
B="https://data.rada.gov.ua/ogd"
mkdir -p "$R/ppz/dict" "$R/ppz/stru" "$R/mps" "$R/zpr"

get() { curl -sS -L --fail --max-time 600 -o "$R/$1" "$B/$2" && echo "ok  $1"; }

get ppz/readme.txt                               zal/ppz/skl9/readme.txt
get ppz/chron-json.zip                           zal/ppz/skl9/chron-json.zip
get ppz/plenary_vote_results-skl9.zip            zal/ppz/skl9/plenary_vote_results-skl9.zip
get ppz/plenary_event_question-skl9.zip          zal/ppz/skl9/plenary_event_question-skl9.zip
get ppz/plenary_agenda-skl9-json.zip             zal/ppz/skl9/plenary_agenda-skl9-json.zip
get ppz/plenary_reporter_question-skl9-json.zip  zal/ppz/skl9/plenary_reporter_question-skl9-json.zip
get ppz/plenary_deputies-skl9.json               zal/ppz/skl9/plenary_deputies-skl9.json
get ppz/dict/agendas_9_skl-json.zip              zal/ppz/skl9/dict/agendas_9_skl-json.zip
get ppz/dict/factions.json                       zal/ppz/skl9/dict/factions.json
get ppz/dict/mps.json                            zal/ppz/skl9/dict/mps.json
get ppz/dict/dates.txt                           zal/ppz/skl9/dict/dates.txt
for x in chron factions mps agendas; do
  get "ppz/stru/$x-stru.xsd"                     "zal/ppz/stru/$x-stru.xsd"
done
get mps/mps09-data-json.zip                      mps/skl9/mps09-data-json.zip
get mps/mp-posts.zip                             mps/skl9/mp-posts.zip
get mps/mp-photo_ids.txt                         mps/skl9/mp-photo_ids.txt
get mps/mp-names_ids.txt                         mps/skl9/mp-names_ids.txt
get zpr/bills_main-skl9-json.zip                 zpr/skl9/bills_main-skl9-json.zip
get zpr/bills_passings-skl9.zip                  zpr/skl9/bills_passings-skl9.zip

for z in "$R"/ppz/*.zip "$R"/ppz/dict/*.zip "$R"/mps/*.zip "$R"/zpr/*.zip; do
  unzip -o -q "$z" -d "${z%.zip}"
done
echo "done: $R"

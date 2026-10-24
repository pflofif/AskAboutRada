# Якість даних

> Згенеровано командою `report` 2026-10-24 14:10 UTC. Конвеєр 1.0.0+b329aace0b1ebf4fa466967da3f6ad1eb1499b8d.

## Джерела

| Джерело | Версія знімка | Отримано |
|---|---|---|
| parlamint | 7b5549a41ac110e2 | 2026-10-24 |
| rada | ea40205ea369a534 | 2026-10-24 |

## Корпус

| Що | Кількість |
|---|---|
| засідання | 433 |
| репліки | 93633 |
| абзаци | 318643 |
| ремарки | 12515 |
| особи | 2617 |
| ID голосування | 471 |
| питання порядку денного | 16076 |
| дні хронології | 510 |
| голосування | 22390 |
| поіменні голоси | 9371796 |
| законопроєкти | 12610 |

## Зіставлення осіб

| Показник | Значення |
|---|---|
| conflicts | 0 |
| persons_by_name_birth | 9 |
| persons_by_photo | 1 |
| persons_by_photo+name_birth | 443 |
| persons_linked | 453 |
| roll_call_ids_linked | 459 |
| unlinked_members | 0 |
| unlinked_members_who_spoke | 0 |

## Вирівнювання стенограм з хронологією

Спільний період: 2019-08-29 … останній день хронології, що є в ParlaMint.

| Роль | direct | fill | none | Частка direct |
|---|---|---|---|---|
| chair | 3123 | 31928 | 3 | 8.9 % |
| guest | 369 | 167 | 0 | 68.8 % |
| regular | 34361 | 593 | 0 | 98.3 % |

| Показник | Значення |
|---|---|
| chair_direct | 3123 |
| chair_fill | 31928 |
| chair_none | 3 |
| days | 336 |
| days_with_chronology | 281 |
| delta_seconds_median | 0 |
| delta_seconds_p90 | 0 |
| guest_direct | 369 |
| guest_fill | 167 |
| regular_direct | 34361 |
| regular_fill | 593 |
| roll_call_votes | 16357 |
| tallies | 16647 |
| utterances_on_days_without_chronology | 23089 |
| votes_anchored | 16192 |

## Голосування за типами

| Тип | Полярність | Кількість | Із якорем у стенограмі |
|---|---|---|---|
| amendment | 0 | 10298 | 8633 |
| whole | 1 | 2294 | 1875 |
| procedural | 0 | 2141 | 1033 |
| shortened_procedure | 0 | 2053 | 1336 |
| basis | 1 | 1390 | 1169 |
| include_in_agenda | 0 | 1057 | 644 |
| adoption | 1 | 956 | 19 |
| shorten_deadline | 0 | 590 | 433 |
| cancel_resolution | -1 | 326 | 198 |
| signal | 0 | 315 | 81 |
| basis_and_whole | 1 | 302 | 298 |
| registration | 0 | 276 | 0 |
| repeat_reading | 0 | 250 | 178 |
| return_or_reject | -1 | 153 | 103 |
| other | 0 | 119 | 78 |
| presidential_proposal | 0 | 111 | 83 |
| fix | 0 | 35 | 31 |

Голосування, які правила не впізнали (`unmatched`), і голосування за законопроєкт без відомої стадії (`title_bill`).
Без стенограми немає фрази головуючого, тож стадія відома лише для прийнятих голосувань (з етапів проходження).

| Період | Голосувань | Не впізнано | Стадія невідома | Частка |
|---|---|---|---|---|
| після стенограм | 6032 | 40 | 933 | 16.1 % |
| зі стенограмою | 16358 | 79 | 23 | 0.6 % |

## Обговорення і промови

| Стадія обговорення | Кількість |
|---|---|
| R2 | 2342 |
| OTHER | 1643 |
| R1 | 1240 |
| ADOPTION | 669 |
| CANCEL | 316 |
| R1W | 302 |
| REJECT | 92 |
| REPEAT | 46 |

| Тип промови | Кількість | Медіана слів |
|---|---|---|
| discussion | 12319 | 200 |
| amendment | 7886 | 109 |
| procedural | 3774 | 5 |
| report | 1987 | 228 |
| co_report | 717 | 194 |
| vote_motive | 627 | 123 |
| faction_statement | 279 | 117 |

| Показник | Значення |
|---|---|
| промови депутатів (є ID голосування) | 26929 |
| змістовні промови для аналізу (не процедурні, у законопроєктах) | 20110 |
| промови в обговореннях законопроєктів | 23008 |

## Звіти для ручного розбору

| Файл | Рядків |
|---|---|
| `agenda_conflicts.csv` | 5 |
| `deputy_id_issues.csv` | 2 |
| `person_link_conflicts.csv` | 0 |
| `unaligned_utterances.csv` | 593 |
| `unknown_vote_kinds.csv` | 1075 |
| `unresolved_speakers.csv` | 0 |


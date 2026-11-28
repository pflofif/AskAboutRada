-- The M3 bill set (docs/en/plans/m3-speech-analysis.md, section 2): two families from each of the eight
-- largest rubrics and one from each of the rest, 10-80 substantive speeches, at least one decisive vote.
with fam as (
  select d.family_key,
         count(*) filter (where s.speech_type not in ('procedural','chair') and s.words <= 1500) speeches,
         sum(s.words) filter (where s.speech_type not in ('procedural','chair') and s.words <= 1500) words
  from debates d join speeches s using (question_id, debate_date)
  where d.family_key is not null and d.family_key <> '5599'
  group by 1
),
main as (
  select distinct on (family_key) family_key, rubric, title from bills where role = 'main' or number = family_key
  order by family_key, (number = family_key) desc
),
ranked as (
  select f.*, m.rubric, m.title,
         row_number() over (partition by m.rubric order by md5(f.family_key || ':m3-bills')) rn
  from fam f join main m using (family_key)
  where f.speeches between 10 and 80 and m.rubric is not null
    and exists (select 1 from vote_events v join debates d2 on d2.question_id = v.question_id
                where d2.family_key = f.family_key and v.polarity in (1, -1))
),
quota as (
  select rubric, case when count(*) over () > 0 and rank() over (order by count(*) desc) <= 8 then 2 else 1 end q
  from ranked group by rubric
)
select r.rubric, r.family_key, r.speeches, r.words, left(r.title, 90) title
from ranked r join quota using (rubric) where r.rn <= quota.q order by r.rubric, r.family_key;

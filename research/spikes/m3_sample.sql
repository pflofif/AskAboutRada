-- Sample for research/spikes/m3_local_llm.py: every substantive speech of family 5599, a stratified
-- sample of the other speech types and one mostly Russian speech; order by md5, so reproducible.
-- psql -At -f research/spikes/m3_sample.sql > sample.json
with base as (
  select s.speech_id, s.person_id, s.speech_type, s.amendment_no, s.words, s.segment_ids, s.text_hash,
         d.stage, d.family_key, d.number, q.title as qtitle, s.debate_date
  from speeches s join debates d using (question_id, debate_date) join agenda_questions q using (question_id)
  where d.family_key is not null and s.speech_type not in ('procedural', 'chair')
),
picked as (
  select b.*, 'family-5599' as grp from base b where family_key = '5599'
  union all
  select x.speech_id, x.person_id, x.speech_type, x.amendment_no, x.words, x.segment_ids, x.text_hash,
         x.stage, x.family_key, x.number, x.qtitle, x.debate_date, 'type-' || x.speech_type
  from (
    select b.*, row_number() over (partition by speech_type order by md5(speech_id || ':m3-spike')) rn
    from base b where family_key <> '5599' and words between 25 and 1500
  ) x
  where rn <= case speech_type when 'discussion' then 12 when 'amendment' then 8 when 'report' then 6 else 4 end
  union all
  select y.speech_id, y.person_id, y.speech_type, y.amendment_no, y.words, y.segment_ids, y.text_hash,
         y.stage, y.family_key, y.number, y.qtitle, y.debate_date, 'lang-ru'
  from (
    select b.*, row_number() over (order by md5(speech_id || ':m3-spike')) rn
    from base b
    where family_key <> '5599' and words between 25 and 1500
      and (select count(*) filter (where g.lang = 'ru') * 2 > count(*) from segments g where g.segment_id = any(b.segment_ids))
  ) y
  where rn <= 3
)
select json_agg(json_build_object(
  'speech_id', p.speech_id, 'group', p.grp, 'speech_type', p.speech_type, 'amendment_no', nullif(p.amendment_no, 0),
  'words', p.words, 'stage', p.stage, 'family_key', p.family_key, 'number', p.number, 'title', p.qtitle,
  'date', p.debate_date, 'text_hash', p.text_hash,
  'names', (select json_agg(json_build_object('surname', n.surname, 'forename', n.forename, 'patronymic', n.patronymic))
            from person_names n where n.person_id = p.person_id),
  'paragraphs', (select json_agg(json_build_object('id', g.segment_id, 'lang', g.lang, 'text', g.text) order by u.i)
                 from unnest(p.segment_ids) with ordinality u(seg, i) join segments g on g.segment_id = u.seg)
) order by p.grp, p.speech_id)
from picked p;

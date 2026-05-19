from pathlib import Path
from lxml import etree
from typing import List, Dict
from datetime import date

ns = {'tei': 'http://www.tei-c.org/ns/1.0'}
XML_ID = '{http://www.w3.org/XML/1998/namespace}id'

CONTEXT_SIZE = 2  

class ParlaMintParser:

    def parse_file(self, file_path: Path) -> List[Dict]:
        """
        Parse a session XML file and return all segments with chronological
        context (prev_segment_ids, next_segment_ids).
        """
        tree = etree.parse(str(file_path))
        root = tree.getroot()

        session_date = self._parse_session_date(root)
        file_name = file_path.name

        segments: List[Dict] = []
        for u in root.findall('.//tei:u', ns):
            speaker_id = (u.get('who') or '').lstrip('#') or None
            role = 'chair' if 'chair' in (u.get('ana') or '') else 'regular'
            u_id = u.get(XML_ID)

            for seg in u.findall('tei:seg', ns):
                seg_id = seg.get(XML_ID) or seg.get('xml:id')
                text = ' '.join(seg.itertext()).strip()

                if not text or len(text) < 10:
                    continue

                segments.append({
                    'segment_id': seg_id,
                    'file_name': file_name,
                    'session_date': session_date,
                    'speaker_id': speaker_id,
                    'role': role,
                    'text': text,
                    'u_id': u_id,
                    'prev_segment_ids': [],
                    'next_segment_ids': [],
                })

        ids = [s['segment_id'] for s in segments]
        for i, seg in enumerate(segments):
            seg['prev_segment_ids'] = ids[max(0, i - CONTEXT_SIZE):i]
            seg['next_segment_ids'] = ids[i + 1: i + 1 + CONTEXT_SIZE]

        return segments

    def _parse_session_date(self, root) -> date | None:
        """
        Find the <meeting ana="...#parla.sitting..."> element and parse its
        `n` attribute as an ISO date.  ElementPath does not support contains(),
        so we iterate all <meeting> elements.
        """
        for meeting in root.findall('.//tei:meeting', ns):
            if '#parla.sitting' in (meeting.get('ana') or ''):
                n = meeting.get('n', '')
                try:
                    return date.fromisoformat(n)
                except ValueError:
                    pass
        return None

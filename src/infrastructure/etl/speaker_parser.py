from pathlib import Path
from lxml import etree
from typing import Dict, Generator, List, Tuple
from datetime import date

ns = {'tei': 'http://www.tei-c.org/ns/1.0'}
XML_ID = '{http://www.w3.org/XML/1998/namespace}id'
XML_LANG = '{http://www.w3.org/XML/1998/namespace}lang'


class SpeakerParser:
    """Parses ParlaMint-UA-listPerson.xml into speakers and their affiliations."""

    def parse_persons(
        self, file_path: Path
    ) -> Generator[Tuple[Dict, List[Dict]], None, None]:
        """Yields (speaker_dict, [affiliation_dict, ...]) for each person."""
        tree = etree.parse(str(file_path))
        root = tree.getroot()

        for person in root.findall('.//tei:person', ns):
            speaker_id = person.get(XML_ID)
            if not speaker_id:
                continue

            full_name, short_name = self._parse_name(person)
            birth_date = self._parse_birth(person)
            image_url = self._parse_image(person)

            speaker = {
                'speaker_id': speaker_id,
                'full_name': full_name or speaker_id,
                'short_name': short_name,
                'birth_date': birth_date,
                'image_url': image_url,
            }

            affiliations = self._parse_affiliations(person, speaker_id)
            yield speaker, affiliations

    def _parse_name(self, person) -> Tuple[str | None, str | None]:
        """Return (full_name, short_name) from the Ukrainian persName block."""
        for persName in person.findall('tei:persName', ns):
            if persName.get(XML_LANG) == 'uk-Latn':
                continue

            forename = persName.findtext('tei:forename', default='', namespaces=ns).strip()
            patronym = ''
            last_name = ''
            for surname in persName.findall('tei:surname', ns):
                if surname.get('type') == 'patronym':
                    patronym = (surname.text or '').strip()
                else:
                    last_name = (surname.text or '').strip()

            parts = [p for p in [last_name, forename, patronym] if p]
            full_name = ' '.join(parts) if parts else None

            if last_name and forename:
                short_name = f"{last_name} {forename[0]}."
                if patronym:
                    short_name += f"{patronym[0]}."
            else:
                short_name = full_name

            return full_name, short_name

        return None, None

    def _parse_birth(self, person) -> date | None:
        birth_el = person.find('tei:birth', ns)
        if birth_el is None:
            return None
        when = birth_el.get('when')
        if not when:
            return None
        try:
            return date.fromisoformat(when)
        except ValueError:
            return None

    def _parse_image(self, person) -> str | None:
        """Return the last figure's graphic URL (usually the most recent photo)."""
        figures = person.findall('tei:figure', ns)
        for figure in reversed(figures):
            graphic = figure.find('tei:graphic', ns)
            if graphic is not None:
                url = graphic.get('url')
                if url:
                    return url
        return None

    def _parse_affiliations(self, person, speaker_id: str) -> List[Dict]:
        affiliations = []
        for aff in person.findall('tei:affiliation', ns):
            ref = (aff.get('ref') or '').lstrip('#')
            role = aff.get('role', '')
            from_str = aff.get('from')
            to_str = aff.get('to')

            if not ref or not from_str:
                continue

            try:
                from_date = date.fromisoformat(from_str)
            except ValueError:
                continue

            to_date: date | None = None
            if to_str:
                try:
                    to_date = date.fromisoformat(to_str)
                except ValueError:
                    pass

            affiliations.append({
                'speaker_id': speaker_id,
                'org_id': ref,
                'role': role,
                'from_date': from_date,
                'to_date': to_date,
            })

        return affiliations

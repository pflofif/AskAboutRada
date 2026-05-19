from pathlib import Path
from lxml import etree
from typing import Dict

ns = {'tei': 'http://www.tei-c.org/ns/1.0'}


class OrgParser:
    """Parses ParlaMint-UA-listOrg.xml into an org_id → Ukrainian name mapping."""

    def parse_org_names(self, file_path: Path) -> Dict[str, str]:
        tree = etree.parse(str(file_path))
        root = tree.getroot()

        org_names: Dict[str, str] = {}
        for org in root.findall('.//tei:org', ns):
            org_id = org.get('{http://www.w3.org/XML/1998/namespace}id')
            if not org_id:
                continue

            name: str | None = None
            for orgName in org.findall('tei:orgName', ns):
                lang = orgName.get('{http://www.w3.org/XML/1998/namespace}lang', '')
                full = orgName.get('full', 'yes')
                if lang == 'uk' and full == 'yes':
                    name = orgName.text
                    break

            if name is None:
                first = org.find('tei:orgName', ns)
                if first is not None:
                    name = first.text

            if name:
                org_names[org_id] = name

        return org_names

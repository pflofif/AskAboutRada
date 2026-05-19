from pathlib import Path

import asyncpg

from infrastructure.etl.org_parser import OrgParser
from infrastructure.etl.parser import ParlaMintParser
from infrastructure.etl.repository import SegmentRepository, SpeakerRepository
from infrastructure.etl.speaker_parser import SpeakerParser


class ETLService:
    def __init__(self, pool: asyncpg.Pool):
        self.pool = pool
        self.org_parser = OrgParser()
        self.speaker_parser = SpeakerParser()
        self.segment_parser = ParlaMintParser()
        self.speaker_repo = SpeakerRepository(pool)
        self.segment_repo = SegmentRepository(pool)

    async def load_speakers(self, data_dir: Path) -> int:
        """
        Load speakers and all of their affiliations.
        Requires:
          - ParlaMint-UA-listPerson.xml
          - ParlaMint-UA-listOrg.xml  (optional: used for org name lookup)
        Returns the number of speakers inserted.
        """
        list_person = data_dir / 'ParlaMint-UA-listPerson.xml'
        list_org = data_dir / 'ParlaMint-UA-listOrg.xml'

        org_names = {}
        if list_org.exists():
            org_names = self.org_parser.parse_org_names(list_org)
            print(f"  ✓ Loaded names for {len(org_names)} organisations")

        count = 0
        for speaker, affiliations in self.speaker_parser.parse_persons(list_person):
            await self.speaker_repo.insert_speaker(speaker)
            await self.speaker_repo.insert_affiliations(affiliations, org_names)
            count += 1

        return count

    async def load_segments(self, data_dir: Path) -> int:
        """
        Walk every year sub-directory under data_dir, parse each session XML
        and insert its segments.  Already-loaded files are skipped.
        Returns total segments inserted across all files.
        """
        session_files = sorted(
            f for f in data_dir.glob('**/*.xml')
            if f.parent.name.isdigit()
        )

        total_segments = 0
        n = len(session_files)

        for i, file_path in enumerate(session_files, 1):
            prefix = f'[{i}/{n}] {file_path.name}'

            if await self.segment_repo.is_file_loaded(file_path.name):
                print(f'  ⏭  {prefix} — already loaded, skipping')
                continue

            try:
                segments = self.segment_parser.parse_file(file_path)
                if segments:
                    await self.segment_repo.insert_segments(segments)
                await self.segment_repo.log_ingestion(file_path.name, len(segments))
                total_segments += len(segments)
                print(f'  ✓  {prefix} — {len(segments)} segments')
            except Exception as exc:
                await self.segment_repo.log_ingestion(
                    file_path.name, 0, status='error', error=str(exc)
                )
                print(f'  ✗  {prefix} — ERROR: {exc}')

        return total_segments

import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from uuid import uuid4

from collect import collect
from enroll import assignments
from register import block, RELEASE


class StarterTest(unittest.TestCase):
    def setUp(self):
        rows = [dict(p, accountId=str(uuid4())) for p in block('vdtest', False)]
        self.config = dict(release=RELEASE, participants=rows)

    def test_balanced_assignments_without_credentials(self):
        result = assignments(self.config)
        self.assertEqual({r['arm'] for r in result.values()}, {'AA','BA','AB','BB'})
        self.assertEqual(len(result), 4)
        self.assertNotIn('password', json.dumps(result))
        self.config['participants'][1]['accountId'] = self.config['participants'][0]['accountId']
        with self.assertRaises(ValueError):
            assignments(self.config)

    def test_reject_inconsistent_group(self):
        self.config['participants'][0]['wood'] = 9999
        with self.assertRaises(ValueError):
            assignments(self.config)

    @patch('collect.clickhouse')
    def test_retry_after_warehouse_failure_and_exclude_foreign_players(self, send):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root / 'roster.json').write_text(json.dumps(self.config))
            (root / 'events').mkdir()
            (root / 'archive').mkdir()
            run = str(uuid4())
            path = root / 'events' / (run + '.json')
            event = dict(runId=run, accountId=str(uuid4()), wood=150, weapon='sword.common', joinedMs=123)
            path.write_text(json.dumps(event))
            with self.assertRaises(ValueError):
                collect(root)
            send.assert_not_called()
            event['accountId'] = self.config['participants'][0]['accountId']
            path.write_text(json.dumps(event))
            send.side_effect = RuntimeError('Offline')
            with self.assertRaises(RuntimeError):
                collect(root)
            self.assertTrue(path.exists())
            send.side_effect = None
            collect(root)
            collect(root)
            self.assertEqual(send.call_count, 2)
            self.assertEqual(send.call_args.args[1][0]['run_id'], run)
            self.assertTrue((root / 'archive' / path.name).exists())

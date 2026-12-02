import json
import tempfile
import unittest
from pathlib import Path

from migrate_legacy_behavior import Normalizer, inspect, lua_literal, read_payload


def shared(kind, value_field, value, name='', **kwargs):
    return {'Type': 'BehaviorDesigner.Runtime.' + kind, 'Name': name, value_field: value, **kwargs}


def task(kind, ident, **fields):
    return {'Type': 'BehaviorDesigner.Runtime.Tasks.' + kind, 'ID': ident, 'Name': kind, 'Instant': True,
            'NodeData': {'Offset': '(0,0)'}, **fields}


def example():
    return {'EntryTask': task('EntryTask', 0),
            'Variables': [shared('SharedBool', 'BooleanmValue', False, 'Ready', IsShared=True)],
            'RootTask': task('Sequence', 1, AbortTypeabortType='None', Children=[
                task('Unity.Math.SetBool', 2, SharedBoolboolValue=shared('SharedBool', 'BooleanmValue', True),
                     SharedBoolstoreResult=shared('SharedBool', 'BooleanmValue', False, 'Ready', IsShared=True)),
                task('Wait', 3, SharedFloatwaitTime=shared('SharedFloat', 'SinglemValue', 0.25)),
                task('Log', 4, SharedStringtext=shared('SharedString', 'StringmValue', 'NPC\'s "ready"\n'))])}


class LegacyMigrationTests(unittest.TestCase):
    def test_unity_yaml_extracts_single_quoted_json_and_preserves_ids(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'Tree.asset'
            payload = example()
            path.write_text('%YAML 1.1\nMonoBehaviour:\n  mBehaviorSource:\n    mTaskData:\n      JSONSerialization: '
                            + "'" + json.dumps(payload).replace("'", "''") + "'\n      fieldSerializationData:\n        byteData: \n", encoding='utf-8')
            actual = read_payload(path)
            self.assertEqual(payload, actual)
            normalized = Normalizer(actual).normalize()
            self.assertEqual(normalized['blackboard']['Ready'], {'type': 'boolean', 'value': False})
            self.assertEqual(normalized['root']['children'][0]['fields']['output'], 'Ready')
            self.assertEqual(normalized['root']['children'][1]['fields']['seconds'], .25)
            self.assertEqual(normalized['root']['children'][2]['id'], '4')
            self.assertIn('\\010', lua_literal(normalized))

    def test_inventory_can_inspect_unsupported_tasks_without_silently_migrating(self):
        source = example()
        source['RootTask']['Children'][1]['Type'] = 'Custom.Movement'
        self.assertEqual(inspect(source)['nodes'][2]['type'], 'Custom.Movement')
        with self.assertRaisesRegex(ValueError, 'unsupported task'):
            Normalizer(source).normalize()

    def test_abort_and_property_mapping_rejected(self):
        source = example()
        source['RootTask']['AbortTypeabortType'] = 'LowerPriority'
        with self.assertRaisesRegex(ValueError, 'conditional abort'):
            Normalizer(source).normalize()
        source = example()
        source['Variables'][0]['PropertyMapping'] = 'Some/Property'
        with self.assertRaisesRegex(ValueError, 'property-mapped'):
            Normalizer(source).normalize()

    def test_binary_and_multiple_payloads_require_explicit_handling(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'Tree.prefab'
            path.write_text('JSONSerialization: \nbyteData: 0123\n', encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'binary'):
                read_payload(path)
            text = "JSONSerialization: '" + json.dumps(example()).replace("'", "''") + "'\n"
            path.write_text(text + text, encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'specify --index'):
                read_payload(path)
            self.assertEqual(read_payload(path, 1), example())

    def test_comparison_and_random_wait_use_native_fields(self):
        source = example()
        source['Variables'].append(shared('SharedInt', 'Int32mValue', 3, 'Ammo', IsShared=True))
        source['RootTask']['Children'] = [task('Unity.Math.IntComparison', 2, Operationoperation='GreaterThanOrEqualTo',
                                             SharedIntinteger1=shared('SharedInt', 'Int32mValue', 0, 'Ammo', IsShared=True),
                                             SharedIntinteger2=shared('SharedInt', 'Int32mValue', 2)),
                                          task('Wait', 3, SharedBoolrandomWait=shared('SharedBool', 'BooleanmValue', True),
                                               SharedFloatrandomWaitMin=shared('SharedFloat', 'SinglemValue', .1),
                                               SharedFloatrandomWaitMax=shared('SharedFloat', 'SinglemValue', .5))]
        children = Normalizer(source).normalize()['root']['children']
        self.assertEqual(children[0]['fields']['args'], {'a': {'var': 'Ammo'}, 'b': 2, 'operator': 'ge'})
        self.assertEqual(children[1]['task'], 'waitRange')
        self.assertEqual(children[1]['fields'], {'min': .1, 'max': .5})


if __name__ == '__main__':
    unittest.main()

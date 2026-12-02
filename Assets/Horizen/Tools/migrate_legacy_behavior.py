#!/usr/bin/env python3
"""Extract a Behavior Designer JSONSerialization payload and normalize a reviewed subset.

No Behavior Designer runtime or Unity YAML dependency is needed. Unsupported tasks,
property mappings, global variables and binary serialization fail closed. The output
is a data-only Lua module for Behavior.migrateLegacy, not an executable task loader.
"""
import argparse
import json
import math
import re
from pathlib import Path

MAX_BYTES = 4 * 1024 * 1024
PREFIX = 'BehaviorDesigner.Runtime.Tasks.'
TYPES = {
    'SharedBool': ('boolean', 'BooleanmValue', False),
    'SharedInt': ('integer', 'Int32mValue', 0),
    'SharedFloat': ('number', 'SinglemValue', 0),
    'SharedString': ('string', 'StringmValue', ''),
    'SharedGameObject': ('entity', 'GameObjectmValue', None),
}
FLOW = {
    'Sequence': 'sequence', 'Selector': 'selector', 'Parallel': 'parallel',
    'ParallelComplete': 'parallelAny', 'ParallelSelector': 'parallelAnySuccess',
    'Inverter': 'inverter', 'ReturnSuccess': 'succeeder', 'ReturnFailure': 'returnFailure',
    'UntilSuccess': 'untilSuccess', 'UntilFailure': 'untilFailure',
}
DECORATORS = {'Inverter', 'ReturnSuccess', 'ReturnFailure', 'UntilSuccess', 'UntilFailure', 'Repeater'}
OPERATORS = {'LessThan': 'lt', 'LessThanOrEqualTo': 'le', 'EqualTo': 'eq',
             'NotEqualTo': 'ne', 'GreaterThanOrEqualTo': 'ge', 'GreaterThan': 'gt'}


def reject_duplicates(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f'duplicate JSON key: {key}')
        result[key] = value
    return result


def parse_json(text):
    def invalid(token):
        raise ValueError(f'nonfinite number: {token}')
    result = json.loads(text, object_pairs_hook=reject_duplicates, parse_constant=invalid)
    if not isinstance(result, dict):
        raise ValueError('expected a Behavior Designer JSON object')
    return result


def read_payload(path, index=None):
    if path.stat().st_size > MAX_BYTES:
        raise ValueError('source exceeds four MiB')
    text = path.read_text(encoding='utf-8-sig')
    if text.lstrip().startswith('{'):
        if index not in (None, 0):
            raise ValueError('standalone JSON contains one payload')
        return parse_json(text)
    # Unity's JSON-serialized external trees/prefabs use a single-quoted YAML scalar.
    # Match only the explicit JSONSerialization field; doubled apostrophes are YAML escapes.
    matches = list(re.finditer(r"(?m)^\s*JSONSerialization:\s*'((?:[^']|'')*)'\s*$", text))
    if not matches:
        raise ValueError('no supported single-quoted JSONSerialization payload; binary serialization is unsupported')
    if index is None:
        if len(matches) != 1:
            raise ValueError(f'{len(matches)} JSON payloads found; specify --index (zero-based)')
        index = 0
    if not 0 <= index < len(matches):
        raise ValueError('payload index outside range')
    scalar = matches[index].group(1).replace("''", "'")
    # Unity writes JSON on one line. Reject multi-line YAML scalar folding rather than guessing content.
    if '\n' in scalar or '\r' in scalar:
        raise ValueError('multiline YAML scalar unsupported; export JSONSerialization as plain JSON')
    return parse_json(scalar)


def fields(value, allowed, context):
    if not isinstance(value, dict):
        raise ValueError(f'{context}: expected object')
    extra = set(value) - set(allowed)
    if extra:
        raise ValueError(f'{context}: unsupported fields {sorted(extra)}')


def scalar(value, kind):
    if kind == 'boolean' and type(value) is bool:
        return value
    if kind == 'integer' and type(value) is int and -(2**31) <= value < 2**31:
        return value
    if kind == 'number' and type(value) in (int, float) and math.isfinite(value) and abs(value) <= 3.4e38:
        return value
    if kind == 'string' and isinstance(value, str) and len(value) <= 4096:
        return value
    if kind == 'entity' and value is None:
        return None
    raise ValueError(f'unsupported {kind} value: {value!r}')


class Normalizer:
    def __init__(self, payload):
        self.payload = payload
        self.board = {}
        self.ids = set()

    def shared(self, value, expected, declaration=False):
        fields(value, {'Type', 'Name', 'IsShared', 'IsGlobal', 'IsDynamic', 'PropertyMapping', 'PropertyMappingOwner',
                       *(spec[1] for spec in TYPES.values())}, 'shared variable')
        native = value.get('Type', '')
        if not native.startswith('BehaviorDesigner.Runtime.') or native.split('.')[-1] not in TYPES:
            raise ValueError(f'unsupported shared variable type {native!r}')
        kind, key, default = TYPES[native.split('.')[-1]]
        if kind != expected:
            raise ValueError(f'shared variable type mismatch: expected {expected}, got {kind}')
        if value.get('IsGlobal') or value.get('IsDynamic') or value.get('PropertyMapping') or value.get('PropertyMappingOwner') is not None:
            raise ValueError('global, dynamic and property-mapped variables require explicit migration')
        if any(name.endswith('mValue') and name != key for name in value):
            raise ValueError('unexpected serialized value field')
        name = value.get('Name')
        if declaration:
            if not isinstance(name, str) or not name or len(name) > 512 or name == 'Self' or name in self.board:
                raise ValueError('invalid or duplicate blackboard variable')
            item = {'type': kind}
            initial = scalar(value.get(key, default), kind)
            if initial is not None:
                item['value'] = initial
            self.board[name] = item
            return name
        if value.get('IsShared'):
            if not isinstance(name, str) or self.board.get(name, {}).get('type') != kind:
                raise ValueError(f'unknown/incompatible shared variable {name!r}')
            return {'var': name}
        return scalar(value.get(key, default), kind)

    def normalize(self):
        fields(self.payload, {'EntryTask', 'RootTask', 'DetachedTasks', 'Variables'}, 'tree')
        if self.payload.get('DetachedTasks'):
            raise ValueError('detached tasks require explicit migration')
        variables = self.payload.get('Variables') or []
        if not isinstance(variables, list) or len(variables) > 128:
            raise ValueError('invalid variable roster')
        for variable in variables:
            native = variable.get('Type', '').split('.')[-1]
            if native not in TYPES:
                raise ValueError(f'unsupported declaration {native}')
            self.shared(variable, TYPES[native][0], True)
        entry = self.payload.get('EntryTask')
        if entry is not None:
            fields(entry, {'Type', 'ID', 'Name', 'Instant', 'NodeData'}, 'entry')
            if entry.get('Type') != PREFIX + 'EntryTask':
                raise ValueError('unexpected entry task')
        return {'schema': 1, 'blackboard': self.board, 'root': self.node(self.payload['RootTask'], 1)}

    def node(self, node, depth):
        if depth > 24 or len(self.ids) >= 256 or not isinstance(node, dict):
            raise ValueError('graph exceeds native limits')
        ident = node.get('ID')
        if type(ident) is not int or ident < 0 or ident in self.ids:
            raise ValueError('invalid or duplicate task ID')
        self.ids.add(ident)
        native = node.get('Type', '')
        if not native.startswith(PREFIX):
            raise ValueError(f'node {ident}: unsupported task {native}')
        kind = native[len(PREFIX):]
        if node.get('Instant', True) is not True:
            raise ValueError(f'node {ident}: non-instant execution requires review')
        fields(node.get('NodeData', {}), {'Offset', 'Comment', 'FriendlyName', 'Collapsed', 'ColorIndex'}, f'node {ident} metadata')
        if node.get('AbortTypeabortType', 'None') != 'None':
            raise ValueError(f'node {ident}: export reviewed guard expressions for conditional aborts')
        result = {'id': str(ident)}
        allowed = {'Type', 'ID', 'Name', 'Instant', 'NodeData', 'AbortTypeabortType', 'Children'}

        def operand(field, expected, default):
            allowed.add(field)
            return self.shared(node[field], expected) if field in node else default

        children = node.get('Children') or []
        if not isinstance(children, list) or len(children) > 64:
            raise ValueError(f'node {ident}: invalid children array')
        if kind in FLOW or kind == 'Repeater':
            if not children or kind in DECORATORS and len(children) != 1:
                raise ValueError(f'node {ident}: invalid native child count')
            result['task'] = FLOW.get(kind, 'repeater')
            if kind == 'Repeater':
                count = operand('SharedIntcount', 'integer', 1)
                forever = operand('SharedBoolrepeatForever', 'boolean', False)
                end = operand('SharedBoolendOnFailure', 'boolean', False)
                if type(forever) is not bool or type(end) is not bool or not forever and (type(count) is not int or count <= 0):
                    raise ValueError('dynamic repeater policies require explicit migration')
                result['fields'] = {'count': 0 if forever else count, 'endOnFailure': end}
            mapped = [self.node(child, depth + 1) for child in children]
            if kind in DECORATORS:
                result['child'] = mapped[0]
            else:
                result['children'] = mapped
        else:
            if children:
                raise ValueError(f'node {ident}: unexpected children')
            if kind == 'Wait':
                duration = operand('SharedFloatwaitTime', 'number', 1)
                random = operand('SharedBoolrandomWait', 'boolean', False)
                low = operand('SharedFloatrandomWaitMin', 'number', 1)
                high = operand('SharedFloatrandomWaitMax', 'number', 1)
                if type(random) is not bool:
                    raise ValueError('dynamic wait mode requires explicit migration')
                result.update(task='waitRange' if random else 'wait', fields={'min': low, 'max': high} if random else {'seconds': duration})
            elif kind == 'Log':
                message = operand('SharedStringtext', 'string', '')
                if operand('SharedBoollogError', 'boolean', False) is not False or operand('SharedBoollogTime', 'boolean', False) is not False:
                    raise ValueError('legacy log severity/time options require review')
                result.update(task='log', fields={'message': message})
            elif kind == 'Unity.Math.SetBool':
                value = operand('SharedBoolboolValue', 'boolean', False)
                output = operand('SharedBoolstoreResult', 'boolean', None)
                if not isinstance(output, dict):
                    raise ValueError('SetBool requires a shared result variable')
                result.update(task='Unity/Math/SetBool', fields={'args': {'value': value}, 'output': output['var']})
            elif kind == 'Unity.Math.IntComparison':
                left = operand('SharedIntinteger1', 'integer', 0)
                right = operand('SharedIntinteger2', 'integer', 0)
                allowed.add('Operationoperation')
                operation = OPERATORS.get(node.get('Operationoperation', 'LessThan'))
                if operation is None:
                    raise ValueError('unknown integer comparison operator')
                result.update(task='Unity/Math/IntComparison', fields={'args': {'a': left, 'b': right, 'operator': operation}})
            else:
                raise ValueError(f'node {ident}: unsupported task {native}; inspect and provide a reviewed normalized export')
        fields(node, allowed, f'node {ident}')
        return result


def inspect(payload):
    """Inventory raw task IDs and fields even when normalization is not possible."""
    output = []
    pending = [(payload.get('RootTask'), 'root', 1)]
    for child in payload.get('DetachedTasks') or []:
        pending.append((child, 'detached', 1))
    while pending:
        node, path, depth = pending.pop()
        if not isinstance(node, dict) or depth > 24 or len(output) >= 4096:
            raise ValueError('invalid or oversized legacy task inventory')
        output.append({'path': path, 'id': node.get('ID'), 'type': node.get('Type'),
                       'abort': node.get('AbortTypeabortType', 'None'),
                       'fields': sorted(set(node) - {'Children', 'NodeData'})})
        for i, child in reversed(list(enumerate(node.get('Children') or []))):
            pending.append((child, f'{path}.{i + 1}', depth + 1))
    return {'nodes': output, 'variables': payload.get('Variables') or []}


def lua_literal(value):
    if value is None:
        return 'nil'
    if type(value) is bool:
        return str(value).lower()
    if type(value) in (int, float):
        return repr(value)
    if isinstance(value, str):
        return '"' + ''.join('\\' + c if c in '\\"' else f'\\{ord(c):03d}' if ord(c) < 32 or ord(c) == 127 else c for c in value) + '"'
    if isinstance(value, list):
        return '{' + ','.join(lua_literal(item) for item in value) + '}'
    if isinstance(value, dict):
        return '{' + ','.join('[' + lua_literal(key) + ']=' + lua_literal(item) for key, item in value.items()) + '}'
    raise ValueError('unsupported literal')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--index', type=int)
    parser.add_argument('--inspect', action='store_true', help='Write raw task/field inventory as JSON instead of normalizing')
    args = parser.parse_args()
    try:
        payload = read_payload(args.source, args.index)
        result = json.dumps(inspect(payload), indent=2, ensure_ascii=False) + '\n' if args.inspect else 'return ' + lua_literal(Normalizer(payload).normalize()) + '\n'
        # Never overwrite legacy assets or an existing migration result.
        with args.output.open('x', encoding='utf-8') as stream:
            stream.write(result)
    except (ValueError, KeyError, TypeError, AttributeError, OSError, RecursionError) as error:
        parser.exit(1, f'Migration rejected: {error}\n')


if __name__ == '__main__':
    main()

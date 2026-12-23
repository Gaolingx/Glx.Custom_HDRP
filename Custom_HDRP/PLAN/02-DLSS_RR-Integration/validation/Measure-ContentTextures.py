import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re


HDRP_KEYWORDS = {
    '_DetailMap': '_DETAIL_MAP',
    '_HeightMap': '_HEIGHTMAP',
    '_SubsurfaceMaskMap': '_SUBSURFACE_MASK_MAP',
}
LIT = '6e4ae4064600d784cac1e41a9e6f2e59'
LAYERED_LIT = '81d02e8644315b742b154842a3a2f98c'


def source_bindings(raw, material_id):
    documents = re.split(r'(?m)^--- !u!\d+ &(-?\d+)[^\n]*\n', raw)
    matches = [body for file_id, body in zip(documents[1::2], documents[2::2]) if file_id == material_id]
    if len(matches) != 1 or not matches[0].startswith('Material:\n'):
        raise ValueError('expected one text-serialized Material document')
    section = re.search(r'(?m)^    m_TexEnvs:( \[\])?\n((?:^    [- ] .*\n)*)', matches[0])
    if not section:
        raise ValueError('missing m_TexEnvs')
    if section[1] and section[2]:
        raise ValueError('unexpected content after empty m_TexEnvs')
    body = section[2]
    entries = list(re.finditer(r'(?m)^    - ([^:\n]+):\n', body))
    if body and (not entries or entries[0].start() != 0):
        raise ValueError('unexpected m_TexEnvs layout')
    bindings = {}
    for i, entry in enumerate(entries):
        end = entries[i + 1].start() if i + 1 < len(entries) else len(body)
        fields = body[entry.end():end]
        matches = re.findall(r'(?m)^        m_Texture: \{fileID: (-?\d+)(?:, guid: ([0-9a-f]{32}), type: \d+)?\}$', fields)
        if len(matches) != 1 or entry[1] in bindings:
            raise ValueError(f'unknown or duplicate texture entry {entry[1]}')
        bindings[entry[1]] = matches[0]
    return bindings


def keyword_hint(shader_guid, name, keywords):
    if shader_guid == LIT and name in HDRP_KEYWORDS:
        keyword = HDRP_KEYWORDS[name]
    elif shader_guid == LAYERED_LIT and name[:-1] in HDRP_KEYWORDS and name[-1:] in ('0', '1', '2', '3'):
        keyword = HDRP_KEYWORDS[name[:-1]] + name[-1]
    else:
        return None
    return {'name': keyword, 'enabledInImportedMaterial': keyword in keywords}


def measure(project, raw):
    inventory = json.loads(raw)
    if (inventory['schemaVersion'] != 3 or inventory['evidenceStatus'] != 'static-evidence-candidate-only' or
            inventory['certificationStatus'] != 'independent-owner-certification-required' or
            inventory['dynamicKeysStatus'] != 'not-inventoried-unknown'):
        raise ValueError('expected a schema-3 static candidate, not a certified inventory')
    slots = Counter()
    materials = {}
    excluded = Counter()
    for scene in inventory['scenes']:
        for component in scene['components']:
            for slot in component['materialSlots']:
                path = slot['materialPath']
                if not path or Path(path).suffix.lower() != '.mat':
                    excluded[path or '<no material asset>'] += 1
                    continue
                key = (path, slot['materialLocalFileId'])
                data = {field: slot[field] for field in ('shaderGuid', 'enabledKeywords', 'textureBindingsStatus', 'textureBindings')}
                if materials.setdefault(key, data) != data:
                    raise ValueError(f'inconsistent imported texture evidence for {key}')
                slots[key] += 1

    totals = Counter()
    unresolved = []
    for (path, local_id), material in sorted(materials.items()):
        try:
            asset = (project / path).resolve()
            if not asset.is_relative_to(project):
                raise ValueError('material path outside project')
            source = asset.read_bytes()
            bindings = source_bindings(source.decode('utf-8-sig').replace('\r\n', '\n'), local_id)
            observations = material['textureBindings']
            observed = {binding['name']: binding for binding in observations}
            if (material['textureBindingsStatus'] != 'imported-saved-properties' or
                    len(observed) != len(observations) or observed.keys() != bindings.keys()):
                raise ValueError('imported saved-property entries differ from source')
            issues = []
            for name, (file_id, guid) in sorted(bindings.items()):
                binding = observed[name]
                status = binding['importedStatus']
                if file_id == '0' and not guid and status == 'null-reference':
                    totals['serializedEmpty'] += 1
                elif file_id != '0' and status == 'resolved':
                    if (binding['assetLocalFileId'] != file_id or
                            (guid and binding['assetGuid'] != guid) or not binding['assetPath']):
                        raise ValueError(f'{name}: resolved texture identity disagrees with source')
                    totals['resolved'] += 1
                elif file_id != '0' and status in ('missing-reference', 'null-reference', 'non-texture-reference'):
                    totals['unresolved'] += 1
                    hint = keyword_hint(material['shaderGuid'], name, material['enabledKeywords'])
                    issues.append(dict(property=name, sourceGuid=guid, sourceLocalFileId=file_id, importedStatus=status,
                                       declaredByShader=binding['shaderTextureProperty'],
                                       effectiveTextureBound=binding['effectiveTextureBound'],
                                       effectiveAssetPath=binding['effectiveAssetPath'], keywordHint=hint))
                else:
                    raise ValueError(f'{name}: cannot reconcile source and imported status {status}')
            if issues:
                unresolved.append(dict(materialPath=path, localFileId=local_id, slots=slots[path, local_id],
                                       sourceSha256=hashlib.sha256(source).hexdigest(), references=issues))
        except (OSError, ValueError, KeyError) as error:
            raise ValueError(f'{path} ({local_id}): {error}') from error
    if not materials:
        raise ValueError('no text-serialized .mat assets to compare')
    return dict(scope='Source material references and imported Editor texture bindings; keyword hints are not GPU use or owner intent.',
                inventorySha256=hashlib.sha256(raw).hexdigest(), materialsCompared=len(materials), slotsCompared=slots.total(),
                excludedSlots=dict(sorted(excluded.items())), counts=dict(totals), unresolved=unresolved)


def main():
    parser = argparse.ArgumentParser(description='Cross-check serialized .mat texture references against a fresh Unity inventory.')
    parser.add_argument('project', type=Path)
    parser.add_argument('inventory', type=Path)
    args = parser.parse_args()
    try:
        result = measure(args.project.resolve(strict=True), args.inventory.read_bytes())
    except (OSError, ValueError, KeyError) as error:
        parser.exit(1, f'Content texture review failed: {error}\n')
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    main()

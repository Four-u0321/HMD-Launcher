#!/usr/bin/env python3
"""把已解压的 release overlay 通过 GitHub Git Data API 提交到 main（兼容 SHA-256 对象格式仓库）。"""
import os
import json
import base64
import urllib.request

REPO = os.environ['GITHUB_REPOSITORY']
TOKEN = os.environ['GH_TOKEN']
SRC = os.environ.get('OVERLAY_DIR', '/tmp/overlay-src')
API = 'https://api.github.com'
SKIP = {'release-source-url.txt', 'release-full-url.txt'}


def req(method, path, data=None):
    body = json.dumps(data).encode('utf-8') if data is not None else None
    r = urllib.request.Request(
        API + path,
        method=method,
        data=body,
        headers={
            'Authorization': 'Bearer ' + TOKEN,
            'Accept': 'application/vnd.github+json',
            'X-GitHub-Api-Version': '2022-11-28',
            'User-Agent': 'hmd-launcher-sync',
            'Content-Type': 'application/json',
        },
    )
    with urllib.request.urlopen(r, timeout=90) as resp:
        return json.load(resp)


def main():
    ref = req('GET', f'/repos/{REPO}/git/ref/heads/main')
    head = ref['object']['sha']
    commit = req('GET', f'/repos/{REPO}/git/commits/{head}')
    base_tree = commit['tree']['sha']

    entries = []
    count = 0
    for root, dirs, names in os.walk(SRC):
        dirs[:] = [d for d in dirs if d != '.git']
        for name in names:
            p = os.path.join(root, name)
            rel = os.path.relpath(p, SRC).replace(os.sep, '/')
            if rel in SKIP:
                continue
            raw = open(p, 'rb').read()
            blob = req('POST', f'/repos/{REPO}/git/blobs', {
                'content': base64.b64encode(raw).decode('ascii'),
                'encoding': 'base64',
            })
            mode = '100755' if os.access(p, os.X_OK) else '100644'
            entries.append({'path': rel, 'mode': mode, 'type': 'blob', 'sha': blob['sha']})
            count += 1
    for victim in sorted(SKIP):
        entries.append({'path': victim, 'mode': '100644', 'type': 'blob', 'sha': None})

    tree = req('POST', f'/repos/{REPO}/git/trees', {'base_tree': base_tree, 'tree': entries})
    new_commit = req('POST', f'/repos/{REPO}/git/commits', {
        'message': 'chore: sync HMD Launcher v1.2.2 source [skip ci]',
        'tree': tree['sha'],
        'parents': [head],
    })
    req('PATCH', f'/repos/{REPO}/git/refs/heads/main', {'sha': new_commit['sha'], 'force': False})
    print(f'[sync] synced {count} files -> {new_commit["sha"]}')


if __name__ == '__main__':
    main()

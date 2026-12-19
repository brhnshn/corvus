"""Report preloaded and total JS/CSS weight for a local Vite build."""
import argparse
import gzip
from html.parser import HTMLParser
import json
from pathlib import Path
from urllib.parse import urlsplit


class Preloads(HTMLParser):
    def __init__(self):
        super().__init__()
        self.paths = set()
        self.external = 0

    def handle_starttag(self, tag, attrs):
        values = dict(attrs)
        if tag == 'script':
            name = values.get('src')
        elif tag == 'link' and values.get('rel') in {'modulepreload', 'stylesheet'}:
            name = values.get('href')
        else:
            return
        if name:
            url = urlsplit(name)
            if url.scheme or url.netloc:
                self.external += 1
                return
            if '..' in Path(url.path).parts:
                raise ValueError('Expected a local asset')
            self.paths.add(url.path.lstrip('/'))


def sizes(names):
    blobs = [assets[name] for name in names]
    return dict(files=len(blobs), bytes=sum(map(len, blobs)),
                gzip_bytes=sum(len(gzip.compress(data, compresslevel=9, mtime=0)) for data in blobs))


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('wwwroot', type=Path)
parser.add_argument('--max-preloaded-gzip', type=int, help='Optional ceiling in bytes')
args = parser.parse_args()
root = args.wwwroot.resolve(strict=True)
html = Preloads()
html.feed((root / 'index.html').read_text(encoding='utf8'))
assets = {path.relative_to(root).as_posix(): path.read_bytes()
          for path in (root / 'assets').rglob('*')
          if path.suffix in {'.js', '.css'} and path.resolve().is_relative_to(root)}
if not html.paths or not html.paths.issubset(assets):
    parser.error('Missing entry assets. Build the web project first.')
early = sizes(html.paths)
print(json.dumps(dict(preloaded=early, total=sizes(assets), external_excluded=html.external), indent=2))
if args.max_preloaded_gzip is not None and early['gzip_bytes'] > args.max_preloaded_gzip:
    parser.error('Preloaded gzip budget exceeded')

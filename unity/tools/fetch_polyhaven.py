"""
Poly Haven（https://polyhaven.com 。素材はすべて CC0）から、3D モデルと写真の素材を取ってくる（2026-12-01）。

  モデル  → Assets/Art/Models/<フォルダー>/<名前>.glb
            Poly Haven の glTF（.gltf ＋ .bin ＋ 画像）を、画像も中に入れた 1 つの .glb にまとめる（Art/Models/README.md の決まり）
  写真の素材 → Assets/Art/Textures/<名前>/
            色（diff）・凹凸（nor_gl）・ざらつき（rough）を取り、Unity 用の mask（R = 金属、A = なめらかさ）も作る

動かし方（unity フォルダーで。学校のネットワークでは UV_NATIVE_TLS=true）:
  uv run --with pillow --with numpy python tools/fetch_polyhaven.py model round_wooden_table_01 Cafe
  uv run --with pillow --with numpy python tools/fetch_polyhaven.py texture herringbone_parquet --res 2k

取ったら、Assets/CREDITS.md に 1 行書く（名前・作った人・出どころ）。作った人は、このスクリプトが表示する
"""

import argparse
import json
import struct
import urllib.request
from pathlib import Path

import numpy as np
from PIL import Image

try:  # 学校のネットワークでは、Windows の証明書を使わないと HTTPS がつながらない
    import truststore
    truststore.inject_into_ssl()
except ImportError:
    pass

ROOT = Path(__file__).resolve().parent.parent / "Assets" / "Art"
API = "https://api.polyhaven.com"


# Poly Haven は、名前のない Python からの取得をことわる（403）ので、道具の名前を名のる
HEADERS = {"User-Agent": "omamagoto-asset-fetch/1.0 (HAL HEW student project)"}


def get_json(url: str) -> dict:
    with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=60) as response:
        return json.load(response)


def get_bytes(url: str) -> bytes:
    with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=120) as response:
        return response.read()


def authors(asset: str) -> str:
    info = get_json(f"{API}/info/{asset}")
    return ", ".join(info.get("authors", {}).keys())


def fetch_model(asset: str, folder: str, res: str) -> None:
    files = get_json(f"{API}/files/{asset}")
    entry = files["gltf"][res]["gltf"]
    gltf = json.loads(get_bytes(entry["url"]))
    include = {name: get_bytes(item["url"]) for name, item in entry["include"].items()}

    # .bin の後ろに画像を足して、1 つのバッファーにする（4 バイトずつそろえる）
    buffer_uri = gltf["buffers"][0]["uri"]
    data = bytearray(include[buffer_uri])
    views = gltf.setdefault("bufferViews", [])
    for image in gltf.get("images", []):
        blob = include[image.pop("uri")]
        while len(data) % 4:
            data.append(0)
        views.append({"buffer": 0, "byteOffset": len(data), "byteLength": len(blob)})
        data.extend(blob)
        image["bufferView"] = len(views) - 1
        image["mimeType"] = "image/png" if blob[:4] == b"\x89PNG" else "image/jpeg"
    while len(data) % 4:
        data.append(0)
    gltf["buffers"] = [{"byteLength": len(data)}]

    text = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    text += b" " * ((4 - len(text) % 4) % 4)
    glb = bytearray()
    glb += struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(text) + 8 + len(data))
    glb += struct.pack("<II", len(text), 0x4E4F534A) + text
    glb += struct.pack("<II", len(data), 0x004E4942) + data

    out = ROOT / "Models" / folder / f"{asset}.glb"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_bytes(glb)
    print(f"作った: {out}（{len(glb) / 1e6:.1f} MB）作った人: {authors(asset)}")


def fetch_texture(asset: str, res: str) -> None:
    files = get_json(f"{API}/files/{asset}")
    out = ROOT / "Textures" / asset
    out.mkdir(parents=True, exist_ok=True)
    for kind, key in (("diff", "Diffuse"), ("nor_gl", "nor_gl"), ("rough", "Rough")):
        if key not in files:
            continue
        item = files[key][res].get("jpg") or files[key][res].get("png")
        path = out / f"{asset}_{kind}_{res}.{'jpg' if 'jpg' in files[key][res] else 'png'}"
        path.write_bytes(get_bytes(item["url"]))
        print("取った:", path)
        if kind == "rough":
            rough = np.asarray(Image.open(path).convert("L"), dtype=np.float32) / 255
            mask = np.zeros(rough.shape + (4,), dtype=np.float32)
            mask[..., 3] = 1 - rough
            mask_path = out / f"{asset}_mask_{res}.png"
            Image.fromarray((mask * 255 + 0.5).astype(np.uint8), "RGBA").save(mask_path)
            path.unlink()  # ざらつきの画像そのものは使わない（mask に入れた）
            print("作った:", mask_path)
    print("作った人:", authors(asset))


def main() -> None:
    parser = argparse.ArgumentParser(description="Poly Haven（CC0）からモデル・写真の素材を取ってくる")
    parser.add_argument("kind", choices=["model", "texture"])
    parser.add_argument("asset", help="Poly Haven の名前（URL の最後）")
    parser.add_argument("folder", nargs="?", default="Cafe", help="モデルを置く Art/Models/ の下のフォルダー")
    parser.add_argument("--res", default=None, help="大きさ（1k・2k）。モデルは 1k、写真の素材は 2k が決まり")
    args = parser.parse_args()
    if args.kind == "model":
        fetch_model(args.asset, args.folder, args.res or "1k")
    else:
        fetch_texture(args.asset, args.res or "2k")


if __name__ == "__main__":
    main()

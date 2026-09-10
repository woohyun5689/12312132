"""Read-only source-video inspection: reproducible sampled frames and labeled contact sheets.

This script does not modify the source video or create game artwork.
"""
import argparse
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tmp/video_analysis_deps"))
import imageio_ffmpeg
from PIL import Image, ImageDraw, ImageFont

parser = argparse.ArgumentParser()
parser.add_argument("--source", default="C:/Users/User/Desktop/2026-09-08 10-33-00.mp4")
parser.add_argument("--interval", type=float, default=10)
parser.add_argument("--times", nargs="*", type=float)
args = parser.parse_args()
source = Path(args.source)
out = ROOT / "output/SanabiVideoAnalysis"
frames = out / "frames"
frames.mkdir(parents=True, exist_ok=True)
ffmpeg = imageio_ffmpeg.get_ffmpeg_exe()
probe = subprocess.run([ffmpeg, "-hide_banner", "-i", str(source)], capture_output=True, text=True, encoding="utf-8", errors="replace")
match = re.search(r"Duration: (\d+):(\d+):(\d+\.\d+)", probe.stderr)
duration = int(match[1]) * 3600 + int(match[2]) * 60 + float(match[3])
print(probe.stderr)
if args.times:
    for t in args.times:
        target = frames / f"detail_{t:07.2f}.png"
        subprocess.run([ffmpeg, "-hide_banner", "-loglevel", "error", "-ss", str(t), "-i", str(source), "-frames:v", "1", "-y", str(target)], check=True)
        print(target)
else:
    subprocess.run([ffmpeg, "-hide_banner", "-loglevel", "error", "-i", str(source), "-vf", f"fps=1/{args.interval},scale=640:-1", "-y", str(frames / "sample_%03d.png")], check=True)
    samples = sorted(frames.glob("sample_*.png"))
    font = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 19)
    metadata = {"source": str(source), "duration_seconds": duration, "interval_seconds": args.interval, "frames": []}
    for offset in range(0, len(samples), 16):
        sheet = Image.new("RGB", (1920, 1192), (14, 17, 23))
        draw = ImageDraw.Draw(sheet)
        for index, path in enumerate(samples[offset:offset+16]):
            with Image.open(path) as frame:
                frame.thumbnail((480, 270))
                x = (index % 4) * 480
                y = (index // 4) * 298 + 28
                sheet.paste(frame, (x, y))
            # ffmpeg fps samples at the center of each interval, approximately.
            t = (offset + index) * args.interval + args.interval * 0.5
            stamp = f"~{int(t)//60:02d}:{t%60:04.1f}  /  sample {offset+index+1:03d}"
            draw.text((x+8, y-25), stamp, fill=(238, 241, 247), font=font)
            metadata["frames"].append({"file": str(path), "approx_seconds": t})
        target = out / f"contact_{offset//16+1:02d}.jpg"
        sheet.save(target, quality=92)
        print(target)
    (out / "video_metadata.json").write_text(json.dumps(metadata, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"duration={duration}, sampled_frames={len(samples)}")

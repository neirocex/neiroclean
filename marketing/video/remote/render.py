"""Render scene.html to a vertical MP4 using Chromium and FFmpeg."""
import argparse
import json
import math
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import wave

import numpy as np
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parent
FPS = 30
RATE = 48000
WIDTH, HEIGHT = 1080, 1920


def require(command):
    path = shutil.which(command)
    if not path and command == "ffmpeg":
        import imageio_ffmpeg
        path = imageio_ffmpeg.get_ffmpeg_exe()
    if not path:
        raise SystemExit(f"{command} is required on PATH.")
    return path


def speech_rms(samples):
    # Estimate speech level from active 20 ms segments, excluding pauses.
    window = RATE // 50
    trimmed = samples[:len(samples) // window * window]
    if not len(trimmed):
        return max(float(np.sqrt(np.mean(samples ** 2))), 1e-6)
    power = np.mean(trimmed.reshape(-1, window) ** 2, axis=1)
    keep = power > max(float(np.max(power)) * .01, 1e-8)
    return float(np.sqrt(np.mean(power[keep]))) if keep.any() else 1e-6


def sound(kind, rng):
    lengths = {"whoosh": .38, "thud": .17, "ding": .55}
    t = np.arange(round(lengths[kind] * RATE)) / RATE
    attack = np.clip(t / .012, 0, 1)
    tail = np.clip((t[-1] - t) / .025, 0, 1)
    if kind == "whoosh":
        white = rng.normal(size=t.size)
        noise = np.convolve(white, np.hanning(21) / 10, mode="same")
        waveform = noise * np.sin(np.pi * t / lengths[kind]) ** 2
    elif kind == "thud":
        waveform = np.sin(2 * np.pi * (91*t + 3*(1-np.exp(-26*t)))) * np.exp(-27*t)
    else:
        waveform = (np.sin(2*np.pi*784*t) + .32*np.sin(2*np.pi*1176*t)) * np.exp(-7*t)
    return waveform * attack * tail


def mix_audio(destination, duration, speech, events, preview_start):
    total = round(duration * RATE)
    mix = np.zeros(total, dtype=np.float32)
    level = 10 ** (-24/20)
    if speech is not None:
        level = speech_rms(speech)
        gain = min(10 ** (-18/20) / level, .86 / max(float(np.max(np.abs(speech))), 1e-6))
        level *= gain
        excerpt = speech[round(preview_start * RATE):round(preview_start * RATE) + total]
        mix[:excerpt.size] = excerpt * gain
    rng = np.random.default_rng(212)
    for time, kind in events:
        effect = sound(kind, rng)
        effect *= level * 10 ** (-16/20) / np.sqrt(np.mean(effect ** 2))
        onset = round((time - preview_start) * RATE)
        start, end = max(onset, 0), min(onset + effect.size, total)
        if end > start:
            mix[start:end] += effect[start-onset:end-onset]
    peak = float(np.max(np.abs(mix)))
    if peak > .96:
        mix *= .96 / peak
    with wave.open(str(destination), "wb") as wav:
        wav.setparams((1, 2, RATE, total, "NONE", "not compressed"))
        wav.writeframes(np.round(mix * 32767).astype("<i2").tobytes())


def read_voice(ffmpeg, source):
    if source is None:
        return None
    pcm = subprocess.check_output([
        ffmpeg, "-v", "error", "-i", str(source), "-vn", "-ac", "1", "-ar", str(RATE),
        "-f", "f32le", "pipe:1",
    ])
    if not pcm:
        raise SystemExit("The voice file contains no decodable audio.")
    return np.frombuffer(pcm, dtype="<f4")


def encode(page, ffmpeg, args, duration, count, audio_file):
    output = args.output.resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    temporary = output.with_name(f".{output.stem}.{os.getpid()}.mp4")
    command = [
        ffmpeg, "-hide_banner", "-loglevel", "error", "-y",
        "-f", "image2pipe", "-framerate", str(FPS), "-vcodec", "png", "-i", "pipe:0",
        "-i", str(audio_file), "-map", "0:v:0", "-map", "1:a:0",
        "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "18", "-preset", "medium",
        "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
        "-vf", "scale=out_color_matrix=bt709",
        "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", str(temporary),
    ]
    try:
        with subprocess.Popen(command, stdin=subprocess.PIPE) as encoder:
            # CDP streams PNG frames directly without writing intermediate images.
            session = page.context.new_cdp_session(page)
            import base64
            for frame in range(count):
                time = args.start + frame / FPS
                page.evaluate("(time) => window.renderAt(time)", time)
                png = session.send("Page.captureScreenshot", {"format": "png", "optimizeForSpeed": True})
                encoder.stdin.write(base64.b64decode(png["data"]))
                if (frame + 1) % 60 == 0 or frame + 1 == count:
                    print(f"{frame + 1}/{count} frames", flush=True)
            encoder.stdin.close()
            if encoder.wait():
                raise RuntimeError("FFmpeg failed to encode the MP4.")
        temporary.replace(output)
    finally:
        temporary.unlink(missing_ok=True)
    print(f"{output} · {count} frames · {duration:.3f} s")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--voice", type=Path, help="MP3/WAV voiceover")
    parser.add_argument("--timeline", type=Path, help="JSON with aligned captions and scene timing")
    parser.add_argument("--duration", type=float, default=32, help="Full duration without voice")
    parser.add_argument("--output", type=Path, default=Path("output.mp4"))
    parser.add_argument("--chromium", help="Path to system Chromium")
    parser.add_argument("--start", type=float, default=0, help="Preview start in seconds")
    parser.add_argument("--preview", type=float, help="Render only this many seconds")
    args = parser.parse_args()
    ffmpeg = require("ffmpeg")
    speech = read_voice(ffmpeg, args.voice)
    duration = len(speech)/RATE + .3 if speech is not None else args.duration
    if not math.isfinite(duration) or duration <= .3 or not 0 <= args.start < duration:
        parser.error("Invalid duration or preview start.")
    if args.preview is not None and (not math.isfinite(args.preview) or args.preview <= 0):
        parser.error("--preview requires a positive duration.")
    length = min(duration-args.start, args.preview) if args.preview else duration-args.start
    count = math.ceil(length * FPS)
    timeline = json.loads(args.timeline.read_text(encoding="utf-8-sig")) if args.timeline else {}
    timeline["duration"] = duration
    config = json.loads((ROOT / "config.json").read_text(encoding="utf-8"))
    import base64
    for key, kind in (("app_video", "video"), ("app_image", "image")):
        asset = ROOT / config[key]
        if asset.is_file():
            mime = "video/mp4" if kind == "video" else "image/png"
            timeline["media"] = {"kind": kind, "src": "data:" + mime + ";base64," + base64.b64encode(asset.read_bytes()).decode()}
            break
    chromium = args.chromium or shutil.which("chromium") or shutil.which("chromium-browser")
    if os.name == "nt" and not chromium:
        for browser_path in ("Microsoft/Edge/Application/msedge.exe", "Google/Chrome/Application/chrome.exe"):
            for key in ("ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA"):
                root = os.environ.get(key)
                if root and (Path(root) / browser_path).is_file():
                    chromium = str(Path(root) / browser_path)
                    break
            if chromium:
                break
        if not chromium:
            parser.error("Edge or Chrome was not found. Pass --chromium with the full path to its .exe.")
    if chromium:
        print(f"Browser: {chromium}", flush=True)
    with tempfile.TemporaryDirectory(prefix="neirocex-") as folder, sync_playwright() as pw:
        browser = pw.chromium.launch(headless=True, executable_path=chromium)
        page = browser.new_page(viewport={"width": WIDTH, "height": HEIGHT}, device_scale_factor=1)
        page.goto((ROOT / "scene.html").as_uri())
        page.evaluate("document.fonts.ready")
        page.evaluate("(options) => window.configure(options)", timeline)
        events = page.evaluate("window.events()")
        audio = Path(folder) / "mix.wav"
        mix_audio(audio, count/FPS, speech, events, args.start)
        encode(page, ffmpeg, args, count/FPS, count, audio)
        browser.close()


if __name__ == "__main__":
    main()

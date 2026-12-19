"""Private stdio worker for the installed 四时小路 VoxCPM2 s0160 model."""
import _winapi
import base64
import gc
import json
import msvcrt
import os
from pathlib import Path
import re
import sys
import tempfile


STYLE_RULES = (
    ("耳语", "悄悄|别出声|小声|耳语|嘘"),
    ("哭腔", "呜呜|难过|想哭|伤心|哭了"),
    ("撒娇", "求求|抱抱|陪陪|好不好嘛|拜托啦"),
    ("无奈", "没办法|算了|唉|无奈|又输了"),
    ("吐槽", "离谱|无语|搞什么|有毒|吐槽|服了|太坑|坑死"),
    ("惊讶", "真的假的|什么情况|居然|不会吧|天哪|哇|[!?！？]{2,}"),
    ("俏皮", "嘿嘿|嘻嘻|猜猜|骗你的|略略"),
    ("温柔", "晚安|别怕|没事的|放心|辛苦|慢慢来"),
    ("认真", "注意|小心|听我说|集合|重要|认真"),
    ("开心", "哈哈|太好了|好耶|开心|赢了|太棒|太强|好棒|耶"),
)


def choose_style(text, mood):
    if mood == "自动":
        return next((style for style, pattern in STYLE_RULES if re.search(pattern, text)), "日常")
    if mood != "日常" and all(mood != style for style, _ in STYLE_RULES):
        raise ValueError("请选择支持的语气")
    return mood


def chunks(text, limit):
    text = " ".join(text.split())
    while text:
        end = min(limit, len(text))
        if len(text) > limit:
            boundary = max(text.rfind(c, 0, limit) for c in "。！？；，,.?! ")
            if boundary >= limit // 3:
                end = boundary + 1
        part, text = text[:end].strip(), text[end:].lstrip()
        if re.search(r"\w", part):
            yield part if part[-1] in "。？！…!?~～.，," else part + "。"


def check_cancel(*_):
    # Exactly one outstanding request. Only a cancellation can arrive during inference.
    if pending or _winapi.PeekNamedPipe(pipe, 0)[0]:
        raise InterruptedError


def warm_audio():
    """Initialize the original resampler and variable-speed path off the critical path."""
    import io
    import librosa
    import numpy as np
    import soundfile
    from librosa.effects import time_stretch

    with io.BytesIO() as source:
        soundfile.write(source, np.zeros(4800, dtype=np.float32), 48000, format="WAV")
        source.seek(0)
        samples, _ = librosa.load(source, sr=16000)
    time_stretch(samples, rate=1.1, n_fft=1024)


def load(root, requested):
    engine = root / "engine"
    study = engine / "whisper-study"
    model_path = study / "models/VoxCPM2"
    if not model_path.is_dir():
        raise FileNotFoundError("找不到 VoxCPM2 底模")
    sys.path[:0] = [str(study / "vendor"), str(root / "scripts"),
                    str(root / "exports/Komichi-VoxCPM2-Share")]
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", HF_HUB_DISABLE_TELEMETRY="1",
                      TOKENIZERS_PARALLELISM="false", OMP_NUM_THREADS="5", OPENBLAS_NUM_THREADS="1",
                      TQDM_DISABLE="1", NUMBA_CACHE_DIR=str(Path(tempfile.gettempdir()) / "Type2Voice-numba"))
    # The studio benchmark masks CUDA at import. Restore the user's selection before torch starts.
    visible = os.environ.get("CUDA_VISIBLE_DEVICES")
    import mood_route
    if requested == "cpu":
        os.environ["CUDA_VISIBLE_DEVICES"] = ""
    elif visible is None:
        os.environ.pop("CUDA_VISIBLE_DEVICES", None)
    else:
        os.environ["CUDA_VISIBLE_DEVICES"] = visible
    import speak
    import torch
    torch.set_num_threads(min(5, os.cpu_count() or 1))
    speak.base = model_path
    for name in speak.expected:
        if not (model_path / name).is_file():
            raise FileNotFoundError(f"缺少 VoxCPM2 文件 {name}")
    adapter = engine / "vox-adapt/runs/raw16/s0160/lora_weights.safetensors"

    def prepare():
        try:
            warm_audio()
        except Exception as exc:
            # Optional only. Actual prompts and speed changes still use the original
            # libraries and report any real decoding errors to the caller.
            print(f"Audio preheat skipped: {exc}", file=sys.stderr)

    import threading
    audio_thread = threading.Thread(target=prepare, daemon=True)
    audio_thread.start()

    def start(device):
        net = speak.model(device=device)
        speak.Adapter(net).set(adapter, speak.SHA)
        if device == "cuda":
            torch.cuda.empty_cache()  # Release the unmerged projection tensors to other apps.
        audio_thread.join()
        return Voice(net, mood_route, torch)

    if requested != "cpu":
        try:
            if not torch.cuda.is_available() or not torch.cuda.is_bf16_supported():
                raise RuntimeError("当前 CUDA 环境不支持 BF16")
            return start("cuda")
        except RuntimeError:
            if requested == "cuda":
                raise
        gc.collect()
        torch.cuda.empty_cache()
    return start("cpu")


def graph_steps(net, torch, warmup):
    """Capture just the fixed-size, deterministic kernels in a throwaway warm-up.

    The worker runs one request at a time. KV tensors are persistent, positions
    are copied on each call, and VoxCPM refills both caches before each sentence.
    Keep variable-length prefill, RNG draws, stop decisions and VAE outside.
    """
    if net.device != "cuda" or os.environ.get("TYPE2VOICE_CUDA_GRAPHS") == "0":
        warmup()
        return False

    originals = []
    captured = []

    def wrap(fn, encoder):
        replay = None

        def step(*args, **kwargs):
            nonlocal replay
            # The feature encoder also processes the entire variable-length prompt.
            if kwargs or (encoder and args[0].shape[1] != 1):
                return fn(*args, **kwargs)
            if replay is not None:
                return replay(*args)
            expected = fn(*args)
            inputs = [x.clone() for x in args]
            graph = torch.cuda.CUDAGraph()
            stream.wait_stream(torch.cuda.current_stream())
            with torch.cuda.stream(stream):
                fn(*inputs)
                graph.capture_begin()
                try:
                    output = fn(*inputs)
                finally:
                    graph.capture_end()
                graph.replay()
            torch.cuda.current_stream().wait_stream(stream)
            if not torch.equal(output, expected):
                raise RuntimeError("CUDA graph changed a warm-up result")

            def execute(*values):
                if len(values) != len(inputs) or any(
                        x.shape != y.shape or x.dtype != y.dtype or x.device != y.device
                        for x, y in zip(values, inputs)):
                    return fn(*values)
                for dst, src in zip(inputs, values):
                    dst.copy_(src)
                graph.replay()
                return output

            replay = execute
            captured.append(fn)
            return expected
        return step

    try:
        stream = torch.cuda.Stream()
        targets = [
            (net.feat_decoder.estimator, "forward"),
            (net.feat_encoder, "forward"),
            (net.base_lm, "forward_step"),
            (net.residual_lm, "forward_step"),
        ]
        originals = [(obj, method, getattr(obj, method)) for obj, method in targets]
        for obj, method, fn in originals:
            setattr(obj, method, wrap(fn, obj is net.feat_encoder))
        warmup()
        if len(captured) != len(originals):
            raise RuntimeError("Incomplete CUDA graph warm-up")
        return True
    except (RuntimeError, TypeError, AttributeError) as exc:
        for obj, method, fn in originals:
            setattr(obj, method, fn)
        print(f"CUDA graph warm-up disabled: {exc}", file=sys.stderr)
    warmup()
    return False


class Voice:
    def __init__(self, net, route, torch):
        self.net, self.route, self.torch = net, route, torch
        self.device = "CPU" if net.device == "cpu" else "GPU · " + torch.cuda.get_device_name()
        self.cache = {}
        self.net.feat_decoder.register_forward_pre_hook(check_cancel)
        with torch.inference_mode():
            # Exercise both the decoder and VAE before reporting ready. This also lets
            # automatic mode fall back to CPU if the GPU cannot run the first patch.
            def warmup():
                self.net.generate_with_prompt_cache(
                    prompt_cache=self.prompt("d02", "d02"), target_text="好。",
                    inference_timesteps=7, max_len=1, retry_badcase=False)
            self.cuda_graphs = graph_steps(net, torch, warmup)

    def prompt(self, ref, voice):
        key = ref, voice
        if key not in self.cache:
            bank = self.route.bank([ref, voice] if voice else [ref])
            path, words = bank[ref]
            self.cache[key] = self.net.build_prompt_cache(
                prompt_text=words, prompt_wav_path=str(path), trim_silence_vad=False,
                reference_wav_path=str(bank[voice][0]) if voice else None)
        return self.cache[key]

    def render(self, part, mood, quality):
        if mood == "耳语":
            job = dict(ref="fw29", seed=36491, steps=15, cfg=2.)
        else:
            job = self.route.plan(part, mood, "adapt", 0)[0]
        prompt = self.prompt(job["ref"], job.get("voice"))
        check_cancel()
        self.torch.manual_seed(job["seed"])
        result, _, _ = self.net.generate_with_prompt_cache(
            prompt_cache=prompt, target_text=part, inference_timesteps=job["steps"] if quality else 7,
            cfg_value=job.get("cfg", 2.), min_len=2, max_len=min(260, max(92, len(part)*4+20)),
            retry_badcase=False)
        return result.cpu().float().numpy().reshape(-1)

    def generate(self, text, mood, speed, quality):
        import numpy as np
        import soxr
        style = choose_style(text, mood)
        with self.torch.inference_mode():
            parts = [self.render(part, style, quality) for part in chunks(text, 36 if style == "耳语" else 72)]
        if not parts:
            raise ValueError("请输入可朗读的文字")
        check_cancel()
        audio = soxr.resample(np.concatenate(parts), self.net.sample_rate, 24000)
        if speed != 1.:
            from librosa.effects import time_stretch
            audio = time_stretch(audio, rate=speed, n_fft=1024)
        peak = float(np.max(abs(audio)))
        if not np.isfinite(peak) or peak < 1e-6:
            raise ValueError("本地模型没有生成有效声音，请调整文字后重试")
        audio *= .95 / peak
        return dict(rate=24000, mood=style, pcm=base64.b64encode(audio.astype("<f4")).decode("ascii"))


def read_commands():
    global pending
    try:
        while True:
            while b"\n" not in pending:
                data, _ = _winapi.ReadFile(pipe, 8192)
                if not data:
                    return
                pending += data
            line, pending = pending.split(b"\n", 1)
            if line.strip() != b"cancel":
                yield line
    except BrokenPipeError:
        return


def main():
    output = sys.stdout
    sys.stdout = sys.stderr

    def reply(**fields):
        print(json.dumps(fields, separators=(",", ":")), file=output, flush=True)

    try:
        voice = load(Path(sys.argv[1]).resolve(), sys.argv[2])
    except Exception as exc:
        reply(error=f"四时小路加载失败 · {exc}")
        return
    reply(device=voice.device, cuda_graphs=voice.cuda_graphs)
    for line in read_commands():
        try:
            result = voice.generate(**json.loads(line))
            check_cancel()
            reply(**result)
        except InterruptedError:
            reply(canceled=True)
        except Exception as exc:
            reply(error=f"四时小路合成失败 · {exc}")


if __name__ == "__main__":
    pipe = msvcrt.get_osfhandle(sys.stdin.fileno())
    pending = b""
    main()

"""Private, persistent GPT-SoVITS V5 process. Only framed JSON goes to stdout."""
import base64
import json
import os
from pathlib import Path
import sys


def emit(**values):
    protocol.write(json.dumps(values, ensure_ascii=True, separators=(",", ":")) + "\n")
    protocol.flush()


def request(profile, job, cuda):
    # Keep the upstream variant's own diffusion schedule. Return each sentence
    # rather than waiting for the last one or enabling lower-quality token cuts.
    return dict(text=job["text"], text_lang=job["lang"], speed_factor=job["speed"],
                ref_audio_path=profile["reference"], prompt_text=profile["prompt"],
                prompt_lang=profile["language"], text_split_method="cut5",
                return_fragment=True, streaming_mode=False, split_bucket=False,
                batch_size=1, parallel_infer=True, use_cuda_graph=cuda,
                use_flash_attention=cuda, fragment_interval=0.18)


def pcm24(rate, audio):
    import numpy as np
    data = np.asarray(audio).reshape(-1)
    if data.dtype == np.int16:
        data = data.astype(np.float32) / 32768
    else:
        data = data.astype(np.float32)
    if not data.size or rate not in (24000, 32000, 44100, 48000) or not np.isfinite(data).all():
        raise ValueError("Invalid output")
    if rate != 24000:
        try:
            import soxr
        except ImportError:
            from scipy.signal import resample_poly
            data = resample_poly(data, 24000, rate)
        else:
            data = soxr.resample(data, rate, 24000, quality="HQ")
    return np.clip(data, -1, 1).astype("<f4").tobytes()


def load(profile):
    root = Path(profile["root"])
    os.chdir(root)
    sys.path[:0] = [str(root / "GPT_SoVITS"), str(root)]
    os.environ["PATH"] = str(root / "runtime") + os.pathsep + os.environ.get("PATH", "")
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", G2PW="0")
    if profile["device"] == "cpu":
        os.environ["CUDA_VISIBLE_DEVICES"] = "-1"
    if (root / "runtime/nltk_data").is_dir():
        os.environ["NLTK_DATA"] = str(root / "runtime/nltk_data")
    if (root / "tools/portable_runtime.py").is_file():
        from tools.portable_runtime import activate
        activate()
    import torch
    import soundfile as sf
    from GPT_SoVITS.TTS_infer_pack.TTS import TTS, TTS_Config
    from process_ckpt import get_sovits_version_from_path_fast

    if not 3 <= sf.info(profile["reference"]).duration <= 10:
        raise UserError("参考音频需要 3–10 秒，请选择清晰的单人录音。")
    try:
        _, variant, lora = get_sovits_version_from_path_fast(profile["soVits"])
    except (KeyError, ValueError) as exc:
        raise UserError("无法识别 .pth，请使用 GPT-SoVITS V5 Dev 或 Turbo 权重。") from exc
    if variant not in ("v5dev", "v5turbo") or variant not in TTS_Config.default_configs:
        raise UserError("引擎或权重不匹配，请使用 GPT-SoVITS V5 Dev / Turbo。")
    conf = dict(TTS_Config.default_configs[variant])
    if lora and not Path(conf["vits_weights_path"]).is_file():
        raise UserError("缺少对应的 V5 底模 s2G" + variant + ".pth，请检查整合包。")
    cuda = profile["device"] != "cpu" and torch.cuda.is_available()
    if not cuda and profile["device"] == "cuda":
        raise UserError("未检测到 CUDA，请检查驱动或切换为 CPU。")
    if not cuda:
        torch.set_num_threads(min(6, torch.get_num_threads()))
    conf.update(device="cuda" if cuda else "cpu", is_half=cuda, version=variant,
                t2s_weights_path=profile["gpt"], vits_weights_path=profile["soVits"])
    # The upstream loader saves paths after loading each component. Its shared
    # WebUI YAML must remain untouched even when the worker is interrupted.
    class InMemoryConfig(TTS_Config):
        def save_configs(self, *args, **kwargs):
            pass
    for name in ("t2s_weights_path", "vits_weights_path", "bert_base_path", "cnhuhbert_base_path"):
        if not Path(conf[name]).exists():
            raise UserError("缺少 " + name + "，请检查权重与整合包中的预训练模型。")
    engine = TTS(InMemoryConfig({"custom": conf}))
    if engine.configs.version != variant:
        raise UserError("加载结果与所选 V5 模型版本不一致。")
    engine.set_ref_audio(profile["reference"])
    emit(ready=("V5 Dev" if variant == "v5dev" else "V5 Turbo") + (" · CUDA" if cuda else " · CPU"))
    return engine, cuda


class UserError(Exception):
    pass


def main():
    profile = json.loads(sys.stdin.readline())
    engine, cuda = load(profile)
    for line in sys.stdin:
        job = json.loads(line)
        produced = False
        for rate, fragment in engine.run(request(profile, job, cuda)):
            # Upstream yields one second of 16 kHz zeroes before raising on failure.
            # Never send this placeholder to the player or the phrase cache.
            if rate == 16000:
                continue
            pcm = pcm24(rate, fragment)
            emit(pcm=base64.b64encode(pcm).decode("ascii"))
            produced = True
        if not produced:
            raise UserError("GPT-SoVITS 没有生成语音，请检查文本和参考音频。")
        emit(done=True)


if __name__ == "__main__":
    protocol = os.fdopen(os.dup(sys.stdout.fileno()), "w", encoding="ascii")
    os.dup2(sys.stderr.fileno(), sys.stdout.fileno())
    sys.stdout = sys.stderr
    try:
        main()
    except UserError as error:
        emit(error=str(error))
    except Exception as error:
        if isinstance(error, ImportError):
            message = "Python 环境缺少 V5 依赖，请检查整合包和解释器。"
        elif "out of memory" in str(error).lower():
            message = "显存或内存不足，请释放其他模型或切换 CPU。"
        elif isinstance(error, FileNotFoundError):
            message = "找不到 V5 依赖文件，请检查完整整合包、底模及参考音频。"
        else:
            message = "请检查 V5 权重是否配套、参考音频和文本是否有效。"
        emit(error=message + " (" + type(error).__name__ + ")")
        if os.environ.get("TYPE2VOICE_SOVITS_DEBUG") == "1":
            raise

"""Offline functional checks for the worker. Run with the voice-studio Python."""
import importlib.util
import os
from pathlib import Path
import sys
import unittest

WORKER = Path(__file__).resolve().parents[1] / 'src/Type2Voice.Studio/local/voxcpm_worker.py'
spec = importlib.util.spec_from_file_location("worker", WORKER)
worker = importlib.util.module_from_spec(spec)
spec.loader.exec_module(worker)


class LocalOptimization(unittest.TestCase):
    def test_audio_warmup_loads_speed_effects(self):
        self.assertTrue(hasattr(worker, 'warm_audio'), 'audio effects are not warmed during model loading')
        worker.warm_audio()
        self.assertIn("librosa.effects", sys.modules)
        self.assertIn("librosa.core.audio", sys.modules)

    def test_unavailable_graph_stream_uses_normal_model(self):
        from types import SimpleNamespace
        from unittest.mock import patch
        def unavailable():
            raise RuntimeError("no graph stream")
        layer = SimpleNamespace(forward_step=object(), forward=object())
        gpu = SimpleNamespace(device="cuda", feat_encoder=layer, base_lm=layer,
                              residual_lm=layer, feat_decoder=SimpleNamespace(estimator=layer))
        calls = []
        with patch.dict(os.environ, TYPE2VOICE_CUDA_GRAPHS="1"):
            self.assertFalse(worker.graph_steps(gpu, SimpleNamespace(cuda=SimpleNamespace(Stream=unavailable)),
                                               lambda: calls.append(1)))
        self.assertEqual(calls, [1])

    def test_cpu_warmup_needs_no_cuda_runtime(self):
        cpu = type("CPU", (), {"device": "cpu"})()
        calls = []
        self.assertFalse(worker.graph_steps(cpu, None, lambda: calls.append(1)))
        self.assertEqual(calls, [1])

    def test_graphs_can_be_disabled_without_loading_cuda(self):
        from unittest.mock import patch
        gpu = type("GPU", (), {"device": "cuda"})()
        calls = []
        with patch.dict(os.environ, TYPE2VOICE_CUDA_GRAPHS="0"):
            self.assertFalse(worker.graph_steps(gpu, None, lambda: calls.append(1)))
        self.assertEqual(calls, [1])


if __name__ == "__main__":
    unittest.main()

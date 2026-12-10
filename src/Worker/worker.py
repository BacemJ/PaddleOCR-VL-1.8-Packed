"""Long-lived PaddleOCR-VL worker process communicating via JSON-Lines."""

from __future__ import annotations

import argparse
import json
import os
import sys
import traceback
from pathlib import Path
from typing import Any

from markdown_sanitizer import resolve_output_path, sanitize_markdown_text_and_tables


def emit(event_type: str, **payload: Any) -> None:
    """Write a single JSON-Line event to stdout and flush immediately."""
    record = {"event": event_type, **payload}
    sys.stdout.write(json.dumps(record, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def configure_model_source(model_source: str) -> None:
    """Set PaddleX model source environment variable when requested."""
    source = (model_source or "auto").strip().lower()
    if source == "huggingface":
        os.environ["PADDLE_PDX_MODEL_SOURCE"] = "huggingface"
    elif source == "modelscope":
        os.environ["PADDLE_PDX_MODEL_SOURCE"] = "modelscope"
    elif source == "bos":
        os.environ["PADDLE_PDX_MODEL_SOURCE"] = "BOS"


def run_smoke_test() -> int:
    """Verify PaddlePaddle and PaddleOCRVL imports and runtime check."""
    try:
        import paddle
        import paddleocr
        from paddleocr import PaddleOCRVL  # noqa: F401

        paddle.utils.run_check()
        cuda_available = bool(paddle.device.is_compiled_with_cuda())
        gpu_count = int(paddle.device.cuda.device_count()) if cuda_available else 0
        emit(
            "smoke_ok",
            paddle_version=getattr(paddle, "__version__", "unknown"),
            paddleocr_version=getattr(paddleocr, "__version__", "unknown"),
            cuda_compiled=cuda_available,
            gpu_count=gpu_count,
        )
        return 0
    except Exception as exc:
        emit("smoke_error", message=str(exc), detail=traceback.format_exc())
        return 1


def create_pipeline(device: str, pipeline_version: str, cpu_threads: int | None) -> Any:
    """Instantiate PaddleOCRVL with the requested device and latest compatible pipeline_version."""
    from paddleocr import PaddleOCRVL

    kwargs: dict[str, Any] = {}
    if device and device != "auto":
        kwargs["device"] = device
    if cpu_threads and cpu_threads > 0 and (not device or device == "cpu"):
        kwargs["cpu_threads"] = cpu_threads

    if pipeline_version and pipeline_version != "auto":
        kwargs["pipeline_version"] = pipeline_version
        return PaddleOCRVL(**kwargs)

    # Try latest known PaddleOCR-VL series versions first, then default constructor.
    for candidate in ("v1.8", "v1.6", "v1.5", None):
        try:
            if candidate is None:
                return PaddleOCRVL(**kwargs)
            return PaddleOCRVL(pipeline_version=candidate, **kwargs)
        except (TypeError, ValueError):
            continue
    return PaddleOCRVL(**kwargs)


def extract_concatenated_markdown(pipeline: Any, results: list[Any]) -> str:
    """Extract and concatenate per-page Markdown strings without saving images."""
    markdown_items: list[Any] = []
    for res in results:
        md_info = getattr(res, "markdown", None)
        if md_info is not None:
            markdown_items.append(md_info)

    if not markdown_items:
        return ""

    if hasattr(pipeline, "concatenate_markdown_pages"):
        merged = pipeline.concatenate_markdown_pages(markdown_items)
        if isinstance(merged, tuple):
            return str(merged[0] or "")
        return str(merged or "")

    parts: list[str] = []
    for item in markdown_items:
        if isinstance(item, dict):
            parts.append(str(item.get("markdown_texts", "")))
        else:
            parts.append(str(item))
    return "\n\n".join(parts)


def is_oom_error(exc: Exception) -> bool:
    """Heuristic check for CUDA / GPU out-of-memory failures."""
    msg = str(exc).lower()
    return any(
        token in msg
        for token in (
            "out of memory",
            "oom",
            "resourceexhausted",
            "cuda error",
            "cublas",
            "cudnn",
        )
    )


def write_text_atomic(target: Path, content: str) -> None:
    """Write UTF-8 text atomically via a .tmp file."""
    target.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = target.with_name(f"{target.name}.tmp")
    tmp_path.write_text(content, encoding="utf-8")
    os.replace(tmp_path, target)


def run_batch(job: dict[str, Any]) -> int:
    """Execute a batch of PDF-to-Markdown conversions."""
    configure_model_source(job.get("model_source", "auto"))

    tasks: list[dict[str, str]] = job.get("tasks", [])
    requested_device: str = job.get("device", "auto")
    pipeline_version: str = job.get("pipeline_version", "auto")
    collision_policy: str = job.get("collision_policy", "skip")
    cpu_threads: int | None = job.get("cpu_threads")

    if job.get("preload_only"):
        emit("loading_model", device=requested_device, pipeline_version=pipeline_version)
        create_pipeline(requested_device, pipeline_version, cpu_threads)
        emit("model_ready", device=requested_device)
        return 0

    if not tasks:
        emit("batch_done", converted=0, skipped=0, failed=0)
        return 0

    emit("loading_model", device=requested_device, pipeline_version=pipeline_version)
    active_device = requested_device
    pipeline = create_pipeline(active_device, pipeline_version, cpu_threads)
    emit("model_ready", device=active_device)

    converted = 0
    skipped = 0
    failed = 0
    total = len(tasks)

    for index, task in enumerate(tasks, start=1):
        input_pdf = Path(task["input_pdf"])
        requested_md = Path(task["output_md"])
        emit("file_started", index=index, total=total, input_pdf=str(input_pdf))

        target_md = resolve_output_path(requested_md, collision_policy)
        if target_md is None:
            skipped += 1
            emit(
                "file_skipped",
                index=index,
                total=total,
                input_pdf=str(input_pdf),
                output_md=str(requested_md),
                reason="already_exists",
            )
            continue

        try:
            try:
                results = list(pipeline.predict(input=str(input_pdf)))
            except Exception as exc:
                if active_device.startswith("gpu") and is_oom_error(exc):
                    emit(
                        "warning",
                        message=f"GPU memory limit reached on {input_pdf.name}; switching to CPU mode.",
                    )
                    active_device = "cpu"
                    pipeline = create_pipeline("cpu", pipeline_version, cpu_threads)
                    results = list(pipeline.predict(input=str(input_pdf)))
                else:
                    raise

            raw_md = extract_concatenated_markdown(pipeline, results)
            clean_md = sanitize_markdown_text_and_tables(raw_md)
            write_text_atomic(target_md, clean_md)
            converted += 1
            emit(
                "file_done",
                index=index,
                total=total,
                input_pdf=str(input_pdf),
                output_md=str(target_md),
                pages=len(results),
            )
        except Exception as exc:
            failed += 1
            emit(
                "file_error",
                index=index,
                total=total,
                input_pdf=str(input_pdf),
                message=str(exc),
            )

    emit("batch_done", converted=converted, skipped=skipped, failed=failed)
    return 0 if failed == 0 else 2


def main() -> int:
    parser = argparse.ArgumentParser(description="PaddleOCR-VL Markdown Worker")
    parser.add_argument("--smoke-test", action="store_true", help="Verify PaddlePaddle & PaddleOCRVL")
    parser.add_argument("--job-file", type=str, help="Path to JSON batch job file")
    args = parser.parse_args()

    if args.smoke_test:
        return run_smoke_test()

    if args.job_file:
        job_data = json.loads(Path(args.job_file).read_text(encoding="utf-8-sig"))
    else:
        raw_stdin = sys.stdin.read().strip()
        if not raw_stdin:
            emit("fatal_error", message="No job payload provided.")
            return 1
        job_data = json.loads(raw_stdin)

    return run_batch(job_data)


if __name__ == "__main__":
    raise SystemExit(main())

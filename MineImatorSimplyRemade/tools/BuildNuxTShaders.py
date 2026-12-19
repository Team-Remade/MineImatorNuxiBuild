"""Rebuild or verify the portable NuxT compute programs; ordinary builds need no shader SDK."""

import argparse
import hashlib
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import time


SHADERS = Path(__file__).resolve().parents[1] / "assets" / "shaders"
OUTPUT = SHADERS / "compiled"
VARIANTS = {"Basic": (0, 0), "SurfaceGraphs": (1, 0), "Volumes": (1, 1), "ConstantVolumes": (1, 1)}


def expand(name):
    source = (SHADERS / name).read_text(encoding="utf-8-sig")
    return re.sub(r'#include "([^"]+)"', lambda m: expand(m[1]), source)


def native_source(source, constant_graphs):
    # Keep one ray tracer. Only change the GL resource declarations and image storage ABI.
    source = source.replace("#version 430 core", "#version 450\n#extension GL_EXT_samplerless_texture_functions : require")
    source, count = re.subn(r"layout\(binding = (\d+)\) uniform (i?)sampler2D",
                            r"layout(set = 0, binding = \1) uniform \2texture2D", source)
    if count != 16:
        raise ValueError(f"Expected 16 scene textures, found {count}")
    start = source.index("uniform int uWidth;")
    end_marker = "uniform int uHdrOutput;"
    end = source.index(end_marker, start) + len(end_marker)
    fields = source[start:end].replace("uniform ", "")
    fields = fields.replace(" = 3.402823e+38", "")
    source = source[:start] + "layout(std140, set = 1, binding = 0) uniform Parameters {\n" + fields + "\n};" + source[end:]
    source = source.replace("layout(rgba32f, binding = 0) uniform image2D AccumulationImage;",
                            "layout(std430, set = 2, binding = 0) buffer Accumulation { vec4 sums[]; };")
    source = re.sub(r"layout\((rgba(?:8|32f)), binding = 1\)",
                    r"layout(\1, set = 2, binding = 1)", source)
    source = source.replace("imageLoad(AccumulationImage, pixel)", "sums[pixel.y * uWidth + pixel.x]")
    if constant_graphs:
        # A graph with no emitted instructions has only literals and implicit position/UV
        # sockets. Use the same output decoder, but don't compile the entire VM into each march.
        source, count = re.subn(r"(void runShaderGraph\([^)]*\)\s*\{).*?^}", r"\1\n    gGraphPosition = position;\n    gGraphUv = uv;\n}",
                                source, flags=re.DOTALL | re.MULTILINE)
        if count != 1:
            raise ValueError("ConstantVolumes needs exactly one graph interpreter")
    return source.replace("imageStore(AccumulationImage, pixel, accumulated);", "sums[pixel.y * uWidth + pixel.x] = accumulated;")


def specialize_opcodes(source):
    # Vulkan specializes before generating machine code. A scene using a Checker
    # should not compile Voronoi, Noise, VectorMath, etc. into every fog shadow ray.
    start = source.index("switch (kind)", source.index("void runShaderGraph("))
    end = source.index("graphStore(o0.x", start)
    def guard(match):
        kind = int(match[1])
        if not 0 <= kind < 64:
            raise ValueError(f"Unknown shader graph opcode {kind}")
        return f"case {kind}: if ((NuxTNodeMask{kind // 32} & {1 << (kind % 32)}u) == 0u) break;"
    cases, count = re.subn(r"case (\d+):", guard, source[start:end])
    if not count:
        raise ValueError("No shader graph instructions to specialize")
    declarations = "\n".join(f"layout(constant_id = {i}) const uint NuxTNodeMask{i} = 0xffffffffu;" for i in range(2))
    return (source[:start] + cases + source[end:]).replace("#extension GL_EXT_samplerless_texture_functions : require",
        "#extension GL_EXT_samplerless_texture_functions : require\n" + declarations)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def check_spirv(data, variant):
    # A valid hash can still refer to the older, unspecialized graph module.
    # Check its actual SpecId decorations without requiring an SDK on test machines.
    if len(data) < 20 or len(data) % 4 or data[:4] != b"\x03\x02\x23\x07":
        raise ValueError(f"{variant}: invalid SPIR-V header")
    words = struct.unpack(f"<{len(data) // 4}I", data)
    ids = []
    pc = 5
    while pc < len(words):
        size, opcode = words[pc] >> 16, words[pc] & 0xffff
        if not size or pc + size > len(words):
            raise ValueError(f"{variant}: truncated SPIR-V instruction at word {pc}")
        if opcode == 71 and size == 4 and words[pc + 2] == 1:  # OpDecorate target SpecId literal
            ids.append(words[pc + 3])
        pc += size
    expected = [0, 1] if variant in ("SurfaceGraphs", "Volumes") else []
    if sorted(ids) != expected:
        raise ValueError(f"{variant}: expected Vulkan specialization IDs {expected}, found {sorted(ids)}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Check fingerprints without running a compiler")
    parser.add_argument("--variant", choices=VARIANTS, help="Rebuild/check one feature variant")
    args = parser.parse_args()
    source = expand("nuxt.comp")
    fingerprint = digest(source.encode())
    for variant in [args.variant] if args.variant else VARIANTS:
        stem = "NuxT." + variant
        manifest = OUTPUT / (stem + ".sha256")
        if args.check:
            expected = [fingerprint, digest((OUTPUT / (stem + ".spv")).read_bytes())]
            if manifest.read_text().splitlines() != expected:
                raise ValueError(f"Stale {stem} programs; regenerate them with {Path(__file__).name}")
            check_spirv((OUTPUT / (stem + ".spv")).read_bytes(), variant)
            print(f"{stem}: source and requested binaries verified")
            continue
        start = time.monotonic()
        with tempfile.TemporaryDirectory(prefix="nuxt-") as work:
            tmp = Path(work)
            comp, raw, spv = [tmp / (stem + ext) for ext in (".comp", ".raw", ".spv")]
            native = native_source(source, variant == "ConstantVolumes")
            specialize = variant in ("SurfaceGraphs", "Volumes")
            comp.write_text(specialize_opcodes(native) if specialize else native, encoding="utf-8")
            graphs, fog = VARIANTS[variant]
            glslc = ["glslc", "--target-env=vulkan1.0", f"-DNUXT_SURFACE_GRAPHS={graphs}", f"-DNUXT_VOLUMES={fog}"]
            subprocess.run([*glslc, comp, "-o", raw], check=True)
            # -O inlines the interpreter into every shadow/march call. Keep calls in the
            # graph variants; promote locals, fold constants and remove dead/duplicate work instead.
            passes = ["-O"] if not graphs else [
                "--eliminate-dead-functions", "--eliminate-local-single-block", "--eliminate-local-single-store",
                "--convert-local-access-chains", "--ssa-rewrite", "--ccp", "--simplify-instructions",
                "--eliminate-dead-branches", "--eliminate-dead-code-aggressive", "--redundancy-elimination"]
            subprocess.run(["spirv-opt", "--target-env=vulkan1.0", *passes, "--compact-ids", raw, "-o", spv], check=True)
            subprocess.run(["spirv-val", "--target-env", "vulkan1.0", spv], check=True)
            data = spv.read_bytes()
            check_spirv(data, variant)
            OUTPUT.mkdir(exist_ok=True)
            (OUTPUT / spv.name).write_bytes(data)
            manifest.write_text("\n".join([fingerprint, digest(data)]) + "\n", encoding="ascii")
            print(f"{stem}: {(OUTPUT / spv.name).stat().st_size:,} bytes SPIR-V in {time.monotonic() - start:.1f}s",
                  flush=True)


if __name__ == "__main__":
    main()

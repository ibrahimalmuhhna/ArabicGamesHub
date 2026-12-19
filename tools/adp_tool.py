"""Generic extent-delta (.adp / ADP1) builder and applier for large Arabized game archives."""
import hashlib
import os
import struct
import zlib

ADP_MAGIC = b"ADP1"


def sha256_file_bytes(path: str) -> bytes:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            b = f.read(4 * 1024 * 1024)
            if not b:
                break
            h.update(b)
    return h.digest()


def _index_orig_chunks(orig_path: str, orig_size: int, chunk_size: int) -> dict[int, list[int]]:
    """Map crc32(chunk) -> [orig_offsets] at every `chunk_size` boundary."""
    idx: dict[int, list[int]] = {}
    with open(orig_path, "rb") as f:
        off = 0
        while off + chunk_size <= orig_size:
            blk = f.read(chunk_size)
            if len(blk) < chunk_size:
                break
            h = zlib.crc32(blk) & 0xFFFFFFFF
            lst = idx.get(h)
            if lst is None:
                idx[h] = [off]
            elif len(lst) < 6:
                lst.append(off)
            off += chunk_size
    return idx


def _try_match(
    orig_f,
    idx: dict[int, list[int]],
    orig_size: int,
    new_buf: memoryview,
    pos: int,
    chunk_size: int,
) -> tuple[int, int] | None:
    if pos + chunk_size > len(new_buf):
        return None
    blk = bytes(new_buf[pos : pos + chunk_size])
    c = zlib.crc32(blk) & 0xFFFFFFFF
    cands = idx.get(c)
    if not cands:
        return None
    for o_off in cands:
        orig_f.seek(o_off)
        if orig_f.read(chunk_size) == blk:
            # Extend forward greedily across 64KB windows!
            m_len = chunk_size
            while pos + m_len < len(new_buf) and o_off + m_len < orig_size:
                step = min(65536, len(new_buf) - (pos + m_len), orig_size - (o_off + m_len))
                orig_f.seek(o_off + m_len)
                ob = orig_f.read(step)
                nb = new_buf[pos + m_len : pos + m_len + step]
                if ob == nb:
                    m_len += step
                else:
                    # Find exact prefix length matching byte-for-byte
                    # Subdivide in 256-byte chunks first for speed
                    sub = 0
                    while sub + 256 <= step and ob[sub : sub + 256] == nb[sub : sub + 256]:
                        sub += 256
                    while sub < step and ob[sub] == nb[sub]:
                        sub += 1
                    m_len += sub
                    break
            return (o_off, m_len)
    return None


def build_delta(orig_path: str, new_path: str, out_adp_path: str, chunk_size: int = 2048) -> tuple[int, int]:
    """
    Compare orig_path vs new_path and emit an ADP1 delta file.
    Returns (literal_bytes, copy_bytes).
    """
    orig_size = os.path.getsize(orig_path)
    new_size = os.path.getsize(new_path)
    orig_sha = sha256_file_bytes(orig_path)
    new_sha = sha256_file_bytes(new_path)

    # For smaller archives (<=150MB) like strings/fonts, use 512B chunks to catch tiny 8-aligned assets too!
    if max(orig_size, new_size) <= 160 * 1024 * 1024 and chunk_size > 512:
        chunk_size = 512

    idx = _index_orig_chunks(orig_path, orig_size, chunk_size)
    ops: list[tuple[int, int, int | bytes]] = []  # (0, src_off, len) or (1, start, end)

    # Read new_path via mmap / bytearray so zero copies happen while scanning
    import mmap
    lit_start = None
    copy_bytes = 0
    lit_bytes = 0

    with open(orig_path, "rb") as orig_f, open(new_path, "rb") as new_f:
        mm = mmap.mmap(new_f.fileno(), 0, access=mmap.ACCESS_READ) if new_size > 0 else b""
        try:
            mv = memoryview(mm)
            pos = 0
            while pos < new_size:
                matched = _try_match(orig_f, idx, orig_size, mv, pos, chunk_size)
                if matched is not None:
                    o_off, m_len = matched
                    if lit_start is not None:
                        ops.append((1, lit_start, pos))
                        lit_bytes += (pos - lit_start)
                        lit_start = None
                    # Merge with previous COPY if contiguous in orig_f
                    if ops and ops[-1][0] == 0 and ops[-1][1] + ops[-1][2] == o_off:
                        prev_op, prev_o, prev_l = ops[-1]
                        ops[-1] = (0, prev_o, prev_l + m_len)
                    else:
                        ops.append((0, o_off, m_len))
                    copy_bytes += m_len
                    pos += m_len
                else:
                    if lit_start is None:
                        lit_start = pos
                    # Advance to next chunk boundary (note: RPF6 files pack entries on 2048/512/8 boundaries)
                    step = chunk_size - (pos % chunk_size) if (pos % chunk_size) != 0 else chunk_size
                    pos = min(new_size, pos + step)

            if lit_start is not None:
                ops.append((1, lit_start, new_size))
                lit_bytes += (new_size - lit_start)

            os.makedirs(os.path.dirname(os.path.abspath(out_adp_path)), exist_ok=True)
            with open(out_adp_path, "wb") as out_f:
                out_f.write(ADP_MAGIC)
                out_f.write(struct.pack("<Q", orig_size))
                out_f.write(orig_sha)
                out_f.write(struct.pack("<Q", new_size))
                out_f.write(new_sha)
                out_f.write(struct.pack("<I", len(ops)))
                for op in ops:
                    if op[0] == 0:
                        out_f.write(b"\x00")
                        out_f.write(struct.pack("<QQ", op[1], op[2]))
                    else:
                        s_i, e_i = op[1], op[2]
                        out_f.write(b"\x01")
                        out_f.write(struct.pack("<Q", e_i - s_i))
                        out_f.write(mv[s_i:e_i])
        finally:
            mv.release() if isinstance(mm, mmap.mmap) else None
            if isinstance(mm, mmap.mmap):
                mm.close()

    return lit_bytes, copy_bytes


def apply_delta(orig_path: str, adp_path: str, out_path: str) -> str:
    """Reconstruct target file from orig_path + ADP1 file and verify exact SHA-256. Returns hex sha256."""
    with open(adp_path, "rb") as af, open(orig_path, "rb") as of:
        magic = af.read(4)
        if magic != ADP_MAGIC:
            raise ValueError(f"Bad ADP magic: {magic!r}")
        orig_size, = struct.unpack("<Q", af.read(8))
        orig_sha = af.read(32)
        new_size, = struct.unpack("<Q", af.read(8))
        new_sha = af.read(32)
        op_count, = struct.unpack("<I", af.read(4))

        actual_orig_sha = sha256_file_bytes(orig_path)
        if os.path.getsize(orig_path) != orig_size or actual_orig_sha != orig_sha:
            raise ValueError("Source file does not match expected vanilla orig_size/sha256")

        h = hashlib.sha256()
        written = 0
        with open(out_path, "wb") as out_f:
            for _ in range(op_count):
                op = af.read(1)[0]
                if op == 0:
                    src_off, length = struct.unpack("<QQ", af.read(16))
                    of.seek(src_off)
                    rem = length
                    while rem > 0:
                        chunk = of.read(min(4 * 1024 * 1024, rem))
                        if not chunk:
                            raise EOFError("Unexpected EOF reading vanilla file")
                        out_f.write(chunk)
                        h.update(chunk)
                        rem -= len(chunk)
                        written += len(chunk)
                elif op == 1:
                    length, = struct.unpack("<Q", af.read(8))
                    rem = length
                    while rem > 0:
                        chunk = af.read(min(4 * 1024 * 1024, rem))
                        if not chunk:
                            raise EOFError("Unexpected EOF reading ADP literal")
                        out_f.write(chunk)
                        h.update(chunk)
                        rem -= len(chunk)
                        written += len(chunk)
                else:
                    raise ValueError(f"Unknown ADP op {op}")

        if written != new_size or h.digest() != new_sha:
            raise ValueError(f"Output mismatch: wrote={written} expected={new_size}")
        return h.hexdigest()

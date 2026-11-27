// jrt_bpk_unpack - Open-source BigPark .bpk (0x0FF512ED XMemCompressSegmentTD + BPK9) unpacker
// Supports Joy Ride Turbo (Xbox 360, Title ID 5841125E) and compatible BigPark BPK9 archives.
//
// Usage:
//   jrt_bpk_unpack <input.bpk> <output_dir>       Extract all files into output_dir
//   jrt_bpk_unpack --list <input.bpk>             List all files without extracting
//   jrt_bpk_unpack --raw <input.bpk> <out.bin>    Decompress outer 0x0FF512ED stream only

#include <algorithm>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

extern "C" {
#include <lzx.h>
#include <mspack.h>
}

namespace {

struct MemStream {
  const uint8_t* src = nullptr;
  size_t src_size = 0;
  size_t src_pos = 0;

  uint8_t* dst = nullptr;
  size_t dst_size = 0;
  size_t dst_pos = 0;
};

int MemRead(mspack_file* handle, void* buf, int bytes) {
  auto* s = reinterpret_cast<MemStream*>(handle);
  size_t avail = s->src_size - s->src_pos;
  size_t n = std::min(static_cast<size_t>(bytes), avail);
  if (n > 0) {
    std::memcpy(buf, s->src + s->src_pos, n);
    s->src_pos += n;
  }
  return static_cast<int>(n);
}

int MemWrite(mspack_file* handle, void* buf, int bytes) {
  auto* s = reinterpret_cast<MemStream*>(handle);
  size_t avail = s->dst_size - s->dst_pos;
  size_t n = std::min(static_cast<size_t>(bytes), avail);
  if (n > 0) {
    std::memcpy(s->dst + s->dst_pos, buf, n);
    s->dst_pos += n;
  }
  return static_cast<int>(n);
}

void* MemAlloc(mspack_system*, size_t bytes) { return std::calloc(1, bytes); }
void MemFree(void* p) { std::free(p); }
void MemCopy(void* src, void* dst, size_t n) { std::memcpy(dst, src, n); }

uint16_t ReadBE16(const uint8_t* p) {
  return uint16_t((uint16_t(p[0]) << 8) | uint16_t(p[1]));
}
uint32_t ReadBE32(const uint8_t* p) {
  return (uint32_t(p[0]) << 24) | (uint32_t(p[1]) << 16) | (uint32_t(p[2]) << 8) | uint32_t(p[3]);
}
uint64_t ReadBE64(const uint8_t* p) {
  return (uint64_t(ReadBE32(p)) << 32) | uint64_t(ReadBE32(p + 4));
}
uint32_t ReadLE32(const uint8_t* p) {
  return uint32_t(p[0]) | (uint32_t(p[1]) << 8) | (uint32_t(p[2]) << 16) | (uint32_t(p[3]) << 24);
}
uint64_t ReadLE64(const uint8_t* p) {
  return uint64_t(ReadLE32(p)) | (uint64_t(ReadLE32(p + 4)) << 32);
}

bool DecompressSegment(const uint8_t* seg, size_t seg_len, uint8_t* out, size_t out_len,
                       int window_bits) {
  // Uncompressed raw segment marker: leading 0x0000 followed by raw payload bytes.
  if (seg_len >= 2 && seg[0] == 0x00 && seg[1] == 0x00 && out_len <= seg_len - 2) {
    std::memcpy(out, seg + 2, out_len);
    return true;
  }

  std::vector<uint8_t> raw_lzx;
  raw_lzx.reserve(seg_len + 32);

  size_t pos = 0;
  size_t total_uncomp = 0;
  while (pos + 2 <= seg_len && total_uncomp < out_len) {
    uint16_t frame_uncomp = 32768;
    uint16_t frame_comp = 0;
    if (seg[pos] == 0xFF) {
      if (pos + 5 > seg_len) break;
      frame_uncomp = ReadBE16(seg + pos + 1);
      frame_comp = ReadBE16(seg + pos + 3);
      pos += 5;
    } else {
      frame_comp = ReadBE16(seg + pos);
      pos += 2;
    }
    if (frame_comp == 0 || pos + frame_comp > seg_len) {
      break;
    }
    raw_lzx.insert(raw_lzx.end(), seg + pos, seg + pos + frame_comp);
    pos += frame_comp;
    total_uncomp += frame_uncomp;
  }

  mspack_system sys{};
  sys.read = MemRead;
  sys.write = MemWrite;
  sys.alloc = MemAlloc;
  sys.free = MemFree;
  sys.copy = MemCopy;

  // Try raw concatenated stream first; if an odd-length frame caused misalignment, pad odd frames.
  auto run_decode = [&](const std::vector<uint8_t>& buf) {
    MemStream src_s{};
    src_s.src = buf.data();
    src_s.src_size = buf.size();
    MemStream dst_s{};
    dst_s.dst = out;
    dst_s.dst_size = out_len;
    lzxd_stream* lzxd = lzxd_init(&sys, reinterpret_cast<mspack_file*>(&src_s),
                                  reinterpret_cast<mspack_file*>(&dst_s), window_bits, 0, 0x8000,
                                  static_cast<off_t>(out_len), 0);
    if (!lzxd) return false;
    int rc = lzxd_decompress(lzxd, static_cast<off_t>(out_len));
    lzxd_free(lzxd);
    return rc == MSPACK_ERR_OK;
  };
  if (run_decode(raw_lzx)) return true;

  // Fallback: handle uncompressed LZX frames or odd-byte frame padding.
  std::vector<uint8_t> padded_lzx;
  padded_lzx.reserve(seg_len + 64);
  pos = 0;
  total_uncomp = 0;
  while (pos + 2 <= seg_len && total_uncomp < out_len) {
    uint16_t frame_uncomp = 32768;
    uint16_t frame_comp = 0;
    if (seg[pos] == 0xFF) {
      if (pos + 5 > seg_len) break;
      frame_uncomp = ReadBE16(seg + pos + 1);
      frame_comp = ReadBE16(seg + pos + 3);
      pos += 5;
    } else {
      frame_comp = ReadBE16(seg + pos);
      pos += 2;
    }
    if (frame_comp == 0 || pos + frame_comp > seg_len) break;
    padded_lzx.insert(padded_lzx.end(), seg + pos, seg + pos + frame_comp);
    if (frame_comp & 1) padded_lzx.push_back(0);
    pos += frame_comp;
    total_uncomp += frame_uncomp;
  }
  return run_decode(padded_lzx);
}

bool DecompressOuterStream(const std::vector<uint8_t>& data, std::vector<uint8_t>& out_buf,
                           bool header_only = false) {
  const size_t file_size = data.size();
  if (file_size < 16 || ReadBE32(data.data()) != 0x0FF512ED) {
    return false;
  }

  const uint32_t flags = ReadBE32(data.data() + 12);
  const size_t blk_size = size_t(32768) << ((flags >> 4) & 3);
  const size_t num_blks = (flags >> 6) & 0xFFFF;
  const bool wide = (flags & 0xC00000) != 0;
  const size_t entry_bits = wide ? 32 : 20;
  const size_t tbl_dwords = (entry_bits * num_blks + 31) >> 5;
  const size_t hdr_plus_tbl = (tbl_dwords + 4) * 4;
  const int window_bits = 17;  // 128 KB XMemCompress window

  std::vector<uint32_t> uncomp_sizes(num_blks, 0);
  uint64_t total_uncomp = 0;
  if (wide) {
    for (size_t i = 0; i < num_blks; ++i) {
      uncomp_sizes[i] = ReadBE32(data.data() + 16 + i * 4);
      total_uncomp += uncomp_sizes[i];
    }
  } else {
    const uint8_t* tbl = data.data() + 16;
    for (size_t i = 0; i < num_blks; ++i) {
      size_t bit_pos = i * 20;
      size_t byte_pos = bit_pos >> 3;
      size_t bit_rem = bit_pos & 7;
      uint32_t v = (uint32_t(tbl[byte_pos]) << 24) | (uint32_t(tbl[byte_pos + 1]) << 16) |
                   (uint32_t(tbl[byte_pos + 2]) << 8) | uint32_t(tbl[byte_pos + 3]);
      uncomp_sizes[i] = (v >> (12 - bit_rem)) & 0xFFFFF;
      total_uncomp += uncomp_sizes[i];
    }
  }

  std::printf("Compressed 0x0FF512ED stream: %zu segments x %zu B -> %llu B uncompressed\n",
              num_blks, blk_size, static_cast<unsigned long long>(total_uncomp));

  size_t needed_bytes = static_cast<size_t>(total_uncomp);
  if (header_only) {
    // Decompress segment 0 first to learn BPK9 header+table size, then stop once we have it.
    std::vector<uint8_t> seg0(uncomp_sizes[0], 0);
    const size_t seg0_end = std::min(blk_size, file_size);
    if (!DecompressSegment(data.data() + hdr_plus_tbl, seg0_end - hdr_plus_tbl, seg0.data(),
                           uncomp_sizes[0], window_bits)) {
      return false;
    }
    if (seg0.size() >= 48 && std::memcmp(seg0.data(), "9KPB", 4) == 0) {
      uint32_t tbl_off = ReadLE32(seg0.data() + 4);
      uint64_t hdr_tbl_sz = ReadLE64(seg0.data() + 24);
      needed_bytes = std::min<size_t>(needed_bytes, static_cast<size_t>(tbl_off + hdr_tbl_sz));
    }
  }

  out_buf.resize(needed_bytes);
  size_t out_off = 0;
  for (size_t i = 0; i < num_blks && out_off < needed_bytes; ++i) {
    const size_t seg_off = (i == 0) ? hdr_plus_tbl : (i * blk_size);
    const size_t seg_end = std::min((i + 1) * blk_size, file_size);
    if (seg_off >= seg_end) {
      std::fprintf(stderr, "Truncated segment %zu\n", i);
      return false;
    }
    std::vector<uint8_t> tmp(uncomp_sizes[i], 0);
    if (!DecompressSegment(data.data() + seg_off, seg_end - seg_off, tmp.data(), uncomp_sizes[i],
                           window_bits)) {
      std::fprintf(stderr, "LZX decode failed at segment %zu (off=0x%zx len=%zu out=%u)\n", i,
                   seg_off, seg_end - seg_off, uncomp_sizes[i]);
      return false;
    }
    size_t to_copy = std::min<size_t>(tmp.size(), needed_bytes - out_off);
    std::memcpy(out_buf.data() + out_off, tmp.data(), to_copy);
    out_off += to_copy;
  }
  return true;
}

bool IsSafeRelativePath(const std::filesystem::path& p) {
  if (p.is_absolute() || p.has_root_name() || p.has_root_directory()) return false;
  for (const auto& part : p) {
    if (part == "..") return false;
  }
  return true;
}

}  // namespace

int main(int argc, char** argv) {
  if (argc < 3) {
    std::fprintf(stderr,
                 "Usage:\n"
                 "  %s <input.bpk> <output_dir>\n"
                 "  %s --list <input.bpk>\n"
                 "  %s --raw <input.bpk> <output.bin>\n",
                 argv[0], argv[0], argv[0]);
    return 1;
  }

  bool list_only = false;
  bool raw_only = false;
  std::string in_path;
  std::string out_path;

  if (std::strcmp(argv[1], "--list") == 0) {
    list_only = true;
    in_path = argv[2];
  } else if (std::strcmp(argv[1], "--raw") == 0) {
    if (argc < 4) {
      std::fprintf(stderr, "Missing output path for --raw\n");
      return 1;
    }
    raw_only = true;
    in_path = argv[2];
    out_path = argv[3];
  } else {
    in_path = argv[1];
    out_path = argv[2];
  }

  std::ifstream in(in_path, std::ios::binary | std::ios::ate);
  if (!in.is_open()) {
    std::fprintf(stderr, "Failed to open %s\n", in_path.c_str());
    return 1;
  }
  const size_t file_size = static_cast<size_t>(in.tellg());
  in.seekg(0);
  std::vector<uint8_t> raw_file(file_size);
  in.read(reinterpret_cast<char*>(raw_file.data()), static_cast<std::streamsize>(file_size));

  std::vector<uint8_t> archive;
  if (file_size >= 4 && ReadBE32(raw_file.data()) == 0x0FF512ED) {
    if (!DecompressOuterStream(raw_file, archive, list_only)) {
      return 2;
    }
  } else {
    archive = std::move(raw_file);
  }

  if (raw_only) {
    std::ofstream out(out_path, std::ios::binary | std::ios::trunc);
    out.write(reinterpret_cast<const char*>(archive.data()),
              static_cast<std::streamsize>(archive.size()));
    std::printf("Wrote raw decompressed archive (%zu bytes) -> %s\n", archive.size(),
                out_path.c_str());
    return 0;
  }

  // Parse BigPark BPK9 ("9KPB") header
  if (archive.size() < 48 || std::memcmp(archive.data(), "9KPB", 4) != 0) {
    std::fprintf(stderr, "Decompressed payload does not start with 9KPB (BPK9) header\n");
    return 3;
  }

  const uint32_t table_off = ReadLE32(archive.data() + 4);
  const uint32_t version = ReadLE32(archive.data() + 8);
  const uint64_t entry_count = ReadLE64(archive.data() + 16);
  const uint64_t total_size = ReadLE64(archive.data() + 32);

  std::printf("BPK9 v%u: %llu files, archive_size=%llu B\n", version,
              static_cast<unsigned long long>(entry_count),
              static_cast<unsigned long long>(total_size));

  namespace fs = std::filesystem;
  const fs::path out_root(out_path);
  size_t extracted = 0;
  uint64_t total_written = 0;

  for (uint64_t i = 0; i < entry_count; ++i) {
    const size_t e_off = table_off + static_cast<size_t>(i) * 64;
    if (e_off + 64 > archive.size()) break;
    const uint8_t* e = archive.data() + e_off;

    const uint64_t data_off = ReadBE64(e + 8);
    const uint64_t data_size = ReadBE64(e + 16);
    const uint64_t name_off = ReadBE64(e + 48);

    std::string rel_path;
    if (name_off + 4 <= archive.size()) {
      uint32_t str_len = ReadBE32(archive.data() + name_off);
      if (str_len > 0 && name_off + 4 + str_len <= archive.size()) {
        size_t actual_len = str_len;
        while (actual_len > 0 && archive[name_off + 4 + actual_len - 1] == '\0') {
          --actual_len;
        }
        rel_path.assign(reinterpret_cast<const char*>(archive.data() + name_off + 4), actual_len);
      }
    }
    if (rel_path.empty()) {
      char buf[64];
      std::snprintf(buf, sizeof(buf), "unnamed_%05llu.bin", static_cast<unsigned long long>(i));
      rel_path = buf;
    }

    // Normalize backslashes to forward slashes for cross-platform paths.
    std::replace(rel_path.begin(), rel_path.end(), '\\', '/');

    if (list_only) {
      std::printf("%10llu  0x%09llx  %s\n", static_cast<unsigned long long>(data_size),
                  static_cast<unsigned long long>(data_off), rel_path.c_str());
      ++extracted;
      total_written += data_size;
      continue;
    }

    if (data_off + data_size > archive.size()) {
      std::fprintf(stderr, "Skipping out-of-bounds entry %llu (%s)\n",
                   static_cast<unsigned long long>(i), rel_path.c_str());
      continue;
    }

    fs::path rel_fs(rel_path);
    if (!IsSafeRelativePath(rel_fs)) {
      std::fprintf(stderr, "Skipping unsafe path: %s\n", rel_path.c_str());
      continue;
    }

    fs::path dst_file = out_root / rel_fs;
    std::error_code ec;
    fs::create_directories(dst_file.parent_path(), ec);
    std::ofstream out(dst_file, std::ios::binary | std::ios::trunc);
    if (!out.is_open()) {
      std::fprintf(stderr, "Failed to create %s\n", dst_file.string().c_str());
      continue;
    }
    out.write(reinterpret_cast<const char*>(archive.data() + data_off),
              static_cast<std::streamsize>(data_size));
    ++extracted;
    total_written += data_size;
  }

  std::printf("%s %zu/%llu files (%llu bytes total)\n", list_only ? "Listed" : "Extracted",
              extracted, static_cast<unsigned long long>(entry_count),
              static_cast<unsigned long long>(total_written));
  return 0;
}

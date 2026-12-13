#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <array>
#include <charconv>
#include <cstring>
#include <string>

#include "engine_signatures.h"

namespace re2zh {
namespace {

static_assert(sizeof(Address) == 4, "The resolver decodes x86 absolute operands");

template <typename T>
T Read(Address at) {
    T value;
    std::memcpy(&value, reinterpret_cast<const void*>(at), sizeof(value));
    return value;
}

Address Rel32Target(Address branch) {
    return branch + 5 + Read<uint32_t>(branch + 1);
}

bool ReadableImageRange(Address base, Address begin, Address end) {
    while (begin < end) {
        MEMORY_BASIC_INFORMATION info{};
        if (!VirtualQuery(reinterpret_cast<const void*>(begin), &info, sizeof(info)) ||
            reinterpret_cast<Address>(info.AllocationBase) != base ||
            info.State != MEM_COMMIT || (info.Protect & (PAGE_GUARD | PAGE_NOACCESS)) ||
            (info.Protect & 0xFF) == PAGE_EXECUTE) {
            return false;
        }
        const Address limit = reinterpret_cast<Address>(info.BaseAddress) + info.RegionSize;
        if (limit <= begin) return false;
        begin = limit;
    }
    return true;
}

struct Pattern {
    std::array<uint8_t, 128> bytes{};
    std::array<bool, 128> fixed{};
    size_t size{}, anchor{}, anchorLength{};

    bool Parse(std::string_view text) {
        size_t run = 0;
        while (!text.empty()) {
            if (size == bytes.size()) return false;
            const auto space = text.find(' ');
            const auto token = text.substr(0, space);
            if (token == "?") {
                run = 0;
            } else {
                if (token.size() != 2) return false;
                const auto end = token.data() + token.size();
                const auto result = std::from_chars(token.data(), end, bytes[size], 16);
                if (result.ec != std::errc{} || result.ptr != end) return false;
                fixed[size] = true;
                if (++run > anchorLength) {
                    anchor = size + 1 - run;
                    anchorLength = run;
                }
            }
            ++size;
            text = space == std::string_view::npos ? std::string_view{} : text.substr(space + 1);
        }
        return anchorLength != 0;
    }

    bool Matches(const uint8_t* data) const {
        if (std::memcmp(data + anchor, bytes.data() + anchor, anchorLength) != 0) return false;
        for (size_t i = 0; i < size; ++i) {
            if (fixed[i] && data[i] != bytes[i]) return false;
        }
        return true;
    }
};

// Font2D must consume the GBK input as 16-bit codes and use 26-byte FontInfo entries.
constexpr auto getCharInfo =
    "55 8B EC 83 EC 08 89 4D FC 0F B7 45 08 8B 4D FC 0F B7 51 56 3B C2 7C ? "
    "0F B7 45 08 8B 4D FC 0F B7 51 58 3B C2 7F ? 0F B7 45 08 8B 4D FC "
    "0F B7 51 56 2B C2 6B C0 1A 8B 4D FC 03 41 68";
constexpr auto putChar =
    "55 8B EC 6A FF 68 ? ? ? ? 64 A1 00 00 00 00 50 83 EC 20 A1 ? ? ? ? 33 C5 50 "
    "8D 45 F4 64 A3 00 00 00 00 89 4D E4 8B 4D E4 E8 ? ? ? ? 85 C0 0F 84 ? ? ? ? "
    "8B 45 E4 8B 48 4E 89 4D E8 8B 55 E8 83 7A 0C 00 74 ? 0F B7 45 08 8B 4D E8 0F B7 51 08";
constexpr auto getCharInfo150 =
    "55 8B EC 83 EC 20 56 57 89 4D FC 0F B7 45 08 8B 4D FC 0F B7 91 E0 00 00 00 3B C2 0F 8C ? ? ? ? "
    "0F B7 45 08 8B 4D FC 0F B7 91 E2 00 00 00 3B C2 0F 8F ? ? ? ? 8B 4D FC E8 ? ? ? ?";
constexpr auto putChar150 =
    "55 8B EC 6A FF 68 ? ? ? ? 64 A1 00 00 00 00 50 83 EC 48 A1 ? ? ? ? 33 C5 50 "
    "8D 45 F4 64 A3 00 00 00 00 89 4D E8 8B 4D E8 E8 ? ? ? ? 85 C0 0F 84 ? ? ? ? "
    "8B 45 E8 8B 88 96 00 00 00 89 4D E4 8B 55 E4 83 7A 0C 00 74 ? 0F B7 45 08 8B 4D E4 0F B7 51 08";
constexpr auto paragraphAlign =
    "55 8B EC 81 EC 78 02 00 00 A1 ? ? ? ? 33 C5 89 45 FC 56 57 "
    "89 8D F4 FD FF FF 8D 85 FC FD FF FF 50 8D 8D C4 FD FF FF E8 ? ? ? ?";

} // namespace

bool EngineImage::Range::Contains(Address at, size_t size) const {
    return begin && at >= begin && at < end && size <= end - at;
}

bool EngineImage::Open(Address base, Logger log) {
    log_ = log;
    if (!base || !ReadableImageRange(base, base, base + sizeof(IMAGE_DOS_HEADER))) return false;
    const auto dos = Read<IMAGE_DOS_HEADER>(base);
    if (dos.e_magic != IMAGE_DOS_SIGNATURE ||
        dos.e_lfanew < static_cast<LONG>(sizeof(dos)) || dos.e_lfanew > 0x10000) {
        return false;
    }
    const Address header = base + dos.e_lfanew;
    if (!ReadableImageRange(base, header, header + sizeof(IMAGE_NT_HEADERS32))) return false;
    const auto nt = Read<IMAGE_NT_HEADERS32>(header);
    if (nt.Signature != IMAGE_NT_SIGNATURE || nt.FileHeader.Machine != IMAGE_FILE_MACHINE_I386 ||
        nt.OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR32_MAGIC ||
        nt.FileHeader.SizeOfOptionalHeader != sizeof(IMAGE_OPTIONAL_HEADER32) ||
        nt.OptionalHeader.SizeOfImage > UINTPTR_MAX - base) {
        return false;
    }
    const Range image{base, base + nt.OptionalHeader.SizeOfImage};
    const Address sections = header + sizeof(nt);
    const size_t tableSize = nt.FileHeader.NumberOfSections * sizeof(IMAGE_SECTION_HEADER);
    if (!image.Contains(sections, tableSize) || !ReadableImageRange(base, sections, sections + tableSize)) {
        return false;
    }
    for (size_t i = 0; i < nt.FileHeader.NumberOfSections; ++i) {
        const auto section = Read<IMAGE_SECTION_HEADER>(sections + i * sizeof(IMAGE_SECTION_HEADER));
        if (section.VirtualAddress >= nt.OptionalHeader.SizeOfImage) return false;
        const Address start = base + section.VirtualAddress;
        const size_t size = section.Misc.VirtualSize;
        if (!image.Contains(start, size)) return false;
        const auto name = std::string_view(reinterpret_cast<const char*>(section.Name),
            strnlen(reinterpret_cast<const char*>(section.Name), sizeof(section.Name)));
        const DWORD flags = section.Characteristics;
        if (!(flags & IMAGE_SCN_MEM_READ) || !size) continue;
        Range* range = nullptr;
        if (name == ".text" && (flags & IMAGE_SCN_MEM_EXECUTE)) range = &code_;
        if (name == ".rdata" && !(flags & (IMAGE_SCN_MEM_EXECUTE | IMAGE_SCN_MEM_WRITE))) range = &constants_;
        if (name == ".data" && (flags & IMAGE_SCN_MEM_WRITE) && !(flags & IMAGE_SCN_MEM_EXECUTE)) range = &data_;
        if (!range) continue;
        if (range->begin || !ReadableImageRange(base, start, start + size)) return false;
        *range = {start, start + size};
    }
    if (!code_.begin || !constants_.begin || !data_.begin) return false;

    // MSVC's x86 ILT is a contiguous array of rel32 jumps before the image's function bodies.
    Address first = code_.begin;
    while (first - code_.begin < 32 && code_.Contains(first) && Read<uint8_t>(first) == 0xCC) ++first;
    Address last = first;
    while (code_.Contains(last, 5) && Read<uint8_t>(last) == 0xE9 &&
           code_.Contains(Rel32Target(last))) {
        last += 5;
    }
    if (last - first >= 32 * 5) {
        ilt_ = {first, last};
        for (Address entry = first; entry < last; entry += 5) {
            if (Rel32Target(entry) < last) {
                ilt_ = {};
                break;
            }
        }
    }
    if (log_) {
        log_("[AOB] PE base=%p, timestamp=%u, ILT entries=%u", reinterpret_cast<void*>(base),
             nt.FileHeader.TimeDateStamp,
             static_cast<unsigned>((ilt_.end - ilt_.begin) / 5));
    }
    return true;
}

bool EngineImage::Check(bool passed, const char* name) const {
    if (!passed && log_) log_("[AOB] SKIP %s: reference validation failed", name);
    return passed;
}

Address EngineImage::Find(Range range, std::string_view signature, const char* name) const {
    Pattern pattern;
    if (!pattern.Parse(signature) || !range.Contains(range.begin, pattern.size)) return 0;
    Address search = range.begin + pattern.anchor;
    const Address end = range.end - pattern.size + pattern.anchor + 1;
    Address match = 0;
    while (search < end) {
        const auto* anchor = static_cast<const uint8_t*>(std::memchr(
            reinterpret_cast<const void*>(search), pattern.bytes[pattern.anchor], end - search));
        if (!anchor) break;
        const auto* candidate = anchor - pattern.anchor;
        if (pattern.Matches(candidate)) {
            if (match) {
                if (log_ && name) log_("[AOB] SKIP %s: multiple matches", name);
                return 0;
            }
            match = reinterpret_cast<Address>(candidate);
        }
        search = reinterpret_cast<Address>(anchor) + 1;
    }
    if (!match && log_ && name) log_("[AOB] SKIP %s: no match", name);
    return match;
}

Address EngineImage::FindCode(std::string_view pattern, const char* name) const {
    return Find({ilt_.end ? ilt_.end : code_.begin, code_.end}, pattern, name);
}

Address EngineImage::FindInFunction(Address function, std::string_view pattern, const char* name) const {
    if (!code_.Contains(function) || !ilt_.begin || function < ilt_.end) return 0;
    Address limit = code_.end;
    for (Address entry = ilt_.begin; entry < ilt_.end; entry += 5) {
        const Address target = Rel32Target(entry);
        if (target > function && target < limit) limit = target;
    }
    return Find({function, limit}, pattern, name);
}

bool EngineImage::IsThunk(Address address) const {
    return ilt_.Contains(address, 5) && (address - ilt_.begin) % 5 == 0;
}

EngineBranch EngineImage::FindThunk(Address target, const char* name) const {
    if (!code_.Contains(target) || !ilt_.begin || target < ilt_.end) return {};
    Address result = 0;
    for (Address entry = ilt_.begin; entry < ilt_.end; entry += 5) {
        if (Rel32Target(entry) != target) continue;
        if (result) {
            if (log_) log_("[AOB] SKIP %s: multiple ILT entries", name);
            return {};
        }
        result = entry;
    }
    if (!result && log_) log_("[AOB] SKIP %s: missing ILT entry", name);
    return {result, target};
}

Address EngineImage::FollowCall(Address call) const {
    if (!code_.Contains(call, 5) || Read<uint8_t>(call) != 0xE8) return 0;
    const Address target = Rel32Target(call);
    return IsThunk(target) ? Rel32Target(target) : 0;
}

Address EngineImage::ReadDataAddress(Address operand, size_t size) const {
    if (!code_.Contains(operand, sizeof(Address))) return 0;
    const Address address = Read<Address>(operand);
    return data_.Contains(address, size) ? address : 0;
}

bool EngineImage::ResolveGlyphs(GlyphAddresses& out) const {
    // Select the layout once. Never combine a font from one ABI with another viewport.
    const auto legacy = FindCode(getCharInfo, nullptr);
    const auto modern = FindCode(getCharInfo150, nullptr);
    if (!Check((legacy != 0) != (modern != 0), "get_char_info layout")) return false;
    GlyphAddresses candidate{};
    candidate.layout = modern ? FontLayout::V150 : FontLayout::Legacy;
    if (log_) log_("[AOB] Font2D layout: %s", modern ? "1.50" : "legacy");
    candidate.getCharInfo = FindThunk(modern ? modern : legacy, "get_char_info");
    candidate.putChar = FindThunk(FindCode(modern ? putChar150 : putChar, "put_char"), "put_char");
    if (!candidate.getCharInfo.site || !candidate.putChar.site) return false;
    if (!(modern ? ResolveViewport150(candidate) : ResolveLegacyViewport(candidate))) return false;
    if (!ResolveTextures(candidate)) return false;
    out = candidate;
    return true;
}

bool EngineImage::ResolveLegacyViewport(GlyphAddresses& out) const {
    const auto function = out.putChar.target;
    const auto x = FindInFunction(function,
        "0F BF 4D 0C 51 B9 ? ? ? ? E8 ? ? ? ? 0F BF D0 89 55 E0 0F BF 45 0C", "glyph scale X");
    const auto y = FindInFunction(function,
        "0F BF 45 10 50 B9 ? ? ? ? E8 ? ? ? ? 0F BF C8 8B 55 EC 0F BF 42 08 03 C8 89 4D DC",
        "glyph scale Y");
    const auto push = FindInFunction(function,
        "68 ? ? ? ? B9 ? ? ? ? E8 ? ? ? ? 88 45 F3 C7 45 FC 00 00 00 00 51", "raw viewport push");
    const auto draw = FindInFunction(function,
        "0F B7 55 DC 52 0F B7 45 D8 50 B9 ? ? ? ? E8 ? ? ? ? C7 45 FC 01 00 00 00 "
        "0F BE 4D F3 85 C9 74 ? B9 ? ? ? ? E8 ? ? ? ? C7 45 FC FF FF FF FF", "glyph sprite draw and pop");
    if (!x || !y || !push || !draw) return false;

    // The scale/push bodies use the same packed viewport ABI (0x24 bytes per viewport).
    out.viewport = ReadDataAddress(x + 6, 0x175);
    out.rawViewport = ReadDataAddress(push + 1, 0x24);
    out.render2d = ReadDataAddress(draw + 11, 1);
    out.scaleX = FollowCall(x + 10);
    out.scaleY = FollowCall(y + 10);
    out.pushViewport = FollowCall(push + 10);
    out.drawSprite = FollowCall(draw + 15);
    out.popViewport = FollowCall(draw + 40);
    constexpr auto viewportAccess =
        "55 8B EC 83 EC 18 89 4D FC 8B 45 FC 83 B8 71 01 00 00 00 7E ? 8B 4D FC "
        "8B 91 71 01 00 00 83 EA 01 6B C2 24 8B 4D FC 8D 54 01 51 89 55 F8 EB ? "
        "8B 45 FC 83 C0 09 89 45 F8 8B 4D F8 89 4D F0";
    if (!Check(out.viewport && out.render2d && out.drawSprite && out.popViewport && out.pushViewport &&
               out.rawViewport == out.viewport + 0x2D &&
               out.viewport == ReadDataAddress(y + 6, 0x175) &&
               out.viewport == ReadDataAddress(push + 6, 0x175) &&
               out.viewport == ReadDataAddress(draw + 36, 0x175) &&
               out.scaleX && out.scaleY && out.scaleX != out.scaleY, "glyph viewport and renderer")) return false;
    if (FindInFunction(out.scaleX, viewportAccess, "viewport X layout") != out.scaleX ||
        FindInFunction(out.scaleY, viewportAccess, "viewport Y layout") != out.scaleY) return false;
    if (!FindInFunction(out.scaleX, "F3 0F 59 00 8B 4D F4 F3 0F 58 41 04", "viewport X origin") ||
        !FindInFunction(out.scaleY, "F3 0F 59 00 8B 4D F4 F3 0F 58 41 08", "viewport Y origin")) return false;
    const auto pushLayout = FindInFunction(out.pushViewport,
        "55 8B EC 51 56 57 89 4D FC 8B 45 FC 83 B8 71 01 00 00 08 7C ? 33 C0 EB ? "
        "8B 4D FC 6B 91 71 01 00 00 24 8B 45 FC 8D 7C 10 51 B9 09 00 00 00 8B 75 08 F3 A5",
        "viewport push layout");
    const auto popLayout = FindInFunction(out.popViewport,
        "55 8B EC 51 89 4D FC 8B 45 FC 83 B8 71 01 00 00 00 7E ? 8B 4D FC "
        "8B 91 71 01 00 00 83 EA 01 8B 45 FC 89 90 71 01 00 00 8B E5 5D C3",
        "viewport pop layout");
    const auto renderer = FindInFunction(out.drawSprite,
        "55 8B EC 81 EC A0 01 00 00 A1 ? ? ? ? 33 C5 89 45 FC 89 8D 04 FF FF FF 83 7D 1C 00 "
        "74 ? 8B 4D 1C E8 ? ? ? ? 85 C0 75 ? 33 C0 E9 ? ? ? ? 83 3D ? ? ? ? 00 7E ? B8 ? ? ? ?",
        "Render2D sprite entry");
    if (!Check(pushLayout == out.pushViewport && popLayout == out.popViewport &&
               renderer == out.drawSprite && ReadDataAddress(renderer + 52, 4) == out.viewport + 0x171 &&
               ReadDataAddress(renderer + 60, 0x175) == out.viewport, "viewport stack ABI")) return false;
    out.baseViewport = out.viewport + 0x09;
    out.viewportArray = out.viewport + 0x51;
    out.viewportCount = out.viewport + 0x171;
    out.viewportStride = 0x24;
    return true;
}

bool EngineImage::ResolveViewport150(GlyphAddresses& out) const {
    const auto lookup = out.getCharInfo.target;
    const auto function = out.putChar.target;
    // Both entry points consult the same raster setup. Verify the fallback array,
    // packed font metrics and argument sizes before exposing them to the hooks.
    const auto raster = FollowCall(lookup + 58);
    if (!Check(raster && raster == FollowCall(function + 43), "Font2D raster setup") ||
        !FindInFunction(lookup,
            "0F B7 45 08 8B 4D FC 0F B7 91 E0 00 00 00 2B C2 6B C0 1A 8B 4D FC 03 81 F2 00 00 00 "
            "89 45 E4 8B 55 E4 0F BF 42 0A 85 C0 7E ? 8B 45 E4 EB ? 33 C0 5F 5E 8B E5 5D C2 04 00",
            "Font2D glyph table") ||
        !FindInFunction(function, "8B 4D F4 64 89 0D 00 00 00 00 59 8B E5 5D C2 2C 00", "put_char return") ||
        !FindCode("8B 45 FC 66 8B 4D 10 66 89 88 92 00 00 00 8B 55 FC 66 8B 45 14 66 89 82 94 00 00 00",
                  "Font2D raster size and style") ||
        !FindCode("66 8B 91 E6 00 00 00 66 89 90 EA 00 00 00 8B 45 D8 0F B7 88 E0 00 00 00 "
                  "BA 31 00 00 00 2B D1 6B C2 1A 8B 4D D8 8B 91 F2 00 00 00 8B 4D D8 66 8B 54 02 0A "
                  "66 89 91 EC 00 00 00 8B 45 D8 66 8B 4D 24 66 89 88 EE 00 00 00", "Font2D metrics")) return false;

    const auto x = FindInFunction(function,
        "0F BF 4D 0C 51 B9 ? ? ? ? E8 ? ? ? ? 0F BF D0 8B 45 EC 0F BF 48 08 03 D1 89 55 C4",
        "glyph scale X");
    const auto push = FindInFunction(function,
        "68 ? ? ? ? B9 ? ? ? ? E8 ? ? ? ? 88 45 F3 C7 45 FC 00 00 00 00 51", "raw viewport push");
    const auto draw = FindInFunction(function,
        "0F B7 55 C8 52 0F B7 45 C4 50 B9 ? ? ? ? E8 ? ? ? ? C7 45 FC 01 00 00 00 "
        "0F BE 4D F3 85 C9 74 ? B9 ? ? ? ? E8 ? ? ? ? C7 45 FC FF FF FF FF", "glyph sprite draw and pop");
    if (!x || !push || !draw) return false;

    constexpr size_t stackSize = 0x19E + sizeof(int);
    out.viewportStride = 0x28;
    out.viewport = ReadDataAddress(x + 6, stackSize);
    out.baseViewport = out.viewport + 0x0E;
    out.rawViewport = ReadDataAddress(push + 1, out.viewportStride);
    out.viewportArray = out.viewport + 0x5E;
    out.viewportCount = out.viewport + 0x19E;
    out.render2d = ReadDataAddress(draw + 11, 1);
    out.scaleX = FollowCall(x + 10);
    out.pushViewport = FollowCall(push + 10);
    out.drawSprite = FollowCall(draw + 15);
    out.popViewport = FollowCall(draw + 40);
    if (!Check(out.viewport && out.render2d && out.drawSprite && out.pushViewport && out.popViewport &&
               out.rawViewport == out.viewport + 0x36 &&
               out.viewport == ReadDataAddress(push + 6, stackSize) &&
               out.viewport == ReadDataAddress(draw + 36, stackSize) && out.scaleX,
               "glyph viewport and renderer")) return false;

    // put_char now computes Y inline. Identify the two scale helpers by their
    // shared stack access and distinct origin loads, then cross-check the X call.
    const std::string scale =
        "55 8B EC 83 EC 18 89 4D FC 8B 45 FC 83 B8 9E 01 00 00 00 7E ? 8B 4D FC "
        "8B 91 9E 01 00 00 83 EA 01 6B C2 28 8B 4D FC 8D 54 01 5E 89 55 F8 EB ? "
        "8B 45 FC 83 C0 0E 89 45 F8 8B 4D F8 89 4D F0 8B 55 F0 89 55 F4 F3 0F 2A 45 08 "
        "8B 45 F4 F3 0F 59 00 8B 4D F4 F3 0F 58 41";
    out.scaleY = FindCode(scale + " 08", "viewport Y layout");
    if (!Check(FindThunk(out.scaleY, "scale Y").site && out.scaleX != out.scaleY &&
               FindInFunction(out.scaleX, scale + " 04", "viewport X layout") == out.scaleX,
               "viewport scale helpers")) return false;
    const auto pushLayout = FindInFunction(out.pushViewport,
        "55 8B EC 51 56 57 89 4D FC 8B 45 FC 83 B8 9E 01 00 00 08 7C ? 33 C0 EB ? "
        "8B 4D FC 6B 91 9E 01 00 00 28 8B 45 FC 8D 7C 10 5E B9 0A 00 00 00 8B 75 08 F3 A5",
        "viewport push layout");
    const auto popLayout = FindInFunction(out.popViewport,
        "55 8B EC 51 89 4D FC 8B 45 FC 83 B8 9E 01 00 00 00 7E ? 8B 4D FC "
        "8B 91 9E 01 00 00 83 EA 01 8B 45 FC 89 90 9E 01 00 00 8B E5 5D C3", "viewport pop layout");
    const auto renderer = FindInFunction(out.drawSprite,
        "55 8B EC 81 EC D8 01 00 00 A1 ? ? ? ? 33 C5 89 45 FC 89 8D D8 FE FF FF 83 7D 1C 00 "
        "74 ? 8B 4D 1C E8 ? ? ? ? 85 C0 75 ? 33 C0 E9 ? ? ? ?", "Render2D sprite entry");
    const auto stack = FindInFunction(out.drawSprite,
        "83 3D ? ? ? ? 00 7E ? B8 ? ? ? ? 8B 88 9E 01 00 00 83 E9 01 6B D1 28 81 C2 ? ? ? ? "
        "89 95 E4 FE FF FF EB ? C7 85 E4 FE FF FF ? ? ? ?", "Render2D viewport");
    return Check(pushLayout == out.pushViewport && popLayout == out.popViewport && renderer == out.drawSprite &&
                 stack && ReadDataAddress(stack + 2, 4) == out.viewportCount &&
                 ReadDataAddress(stack + 10, stackSize) == out.viewport &&
                 ReadDataAddress(stack + 28, out.viewportStride) == out.viewportArray &&
                 ReadDataAddress(stack + 46, out.viewportStride) == out.baseViewport, "viewport stack ABI");
}

bool EngineImage::ResolveTextures(GlyphAddresses& out) const {
    // Native FontRaster allocates, creates and frees the same texture type used by the patch.
    const bool modern = out.layout == FontLayout::V150;
    const auto texture = FindCode(modern ?
        "B9 ? ? ? ? E8 ? ? ? ? 8B 8D 48 FF FF FF 89 01 6A 01 6A 0B 6A 01 8B 95 3C FF FF FF 52 "
        "8B 85 4C FF FF FF 50 8B 8D 48 FF FF FF 8B 09 E8 ? ? ? ? 85 C0 75 ? 8B 95 48 FF FF FF "
        "8B 02 50 B9 ? ? ? ? E8 ? ? ? ? 8B 8D 48 FF FF FF C7 01 00 00 00 00" :
        "B9 ? ? ? ? E8 ? ? ? ? 8B 4D 8C 89 01 6A 01 6A 0B 6A 01 8B 55 84 52 8B 45 94 50 "
        "8B 4D 8C 8B 09 E8 ? ? ? ? 85 C0 75 ? 8B 55 8C 8B 02 50 B9 ? ? ? ? E8 ? ? ? ? "
        "8B 4D 8C C7 01 00 00 00 00", "FontRaster texture creation");
    if (!texture) return false;
    out.textureManager = ReadDataAddress(texture + 1, 1);
    out.textureAlloc = FollowCall(texture + 5);
    out.textureCreate = FollowCall(texture + (modern ? 46 : 34));
    out.textureFree = FollowCall(texture + (modern ? 69 : 54));
    if (!Check(out.textureManager && out.textureManager == ReadDataAddress(texture + (modern ? 65 : 50), 1) &&
               out.textureAlloc && out.textureFree && out.textureAlloc != out.textureFree &&
               out.textureCreate, "FontRaster texture manager calls")) return false;
    const auto alloc = FindInFunction(out.textureAlloc,
        "55 8B EC 6A FF 68 ? ? ? ? 64 A1 00 00 00 00 50 83 EC 14 A1 ? ? ? ? 33 C5 50 "
        "8D 45 F4 64 A3 00 00 00 00 89 4D E4 6A 7C E8 ? ? ? ? 83 C4 04 89 45 EC", "texture allocation entry");
    const auto releaseTexture = FindInFunction(out.textureFree,
        "55 8B EC 83 EC 14 89 4D FC C7 45 F4 00 00 00 00 83 7D 08 00 0F 84 ? ? ? ? "
        "8B 45 08 83 78 0C 01 75 ? 8B 4D FC 83 79 34 00 74 ?", "texture release entry");
    if (alloc != out.textureAlloc || releaseTexture != out.textureFree) return false;
    const auto create = FindInFunction(out.textureCreate,
        "55 8B EC 83 EC 0C 89 4D F8 8B 45 F8 83 C0 78 50 8B 4D 18 51 8B 55 14 52 E8 ? ? ? ? "
        "83 C4 04 50 6A 00 8B 45 10 50 8B 4D 0C 51 8B 55 08 52 A1 ? ? ? ? 50 E8 ? ? ? ?",
        "Texture2D device and layout");
    out.d3dDevice = ReadDataAddress(create + 48, sizeof(void*));
    return Check(create == out.textureCreate && out.d3dDevice, "Texture2D device");
}

bool EngineImage::ResolveCaseConversion(EngineBranch& lower, EngineBranch& upper) const {
    const auto pair = FindCode(
        "55 8B EC 8B 45 08 83 C0 20 5D C3 CC CC CC CC CC 55 8B EC 8B 45 08 83 E8 20 5D C3",
        "CodePageC3 case conversion pair");
    if (!pair) return false;
    lower = FindThunk(pair, "CodePageC3::tolower");
    upper = FindThunk(pair + 16, "CodePageC3::toupper");
    if (!lower.site || !upper.site) return false;
    const auto initializer = FindCode(
        "C7 05 ? ? ? ? ? ? ? ? C7 05 ? ? ? ? ? ? ? ? C7 05 ? ? ? ? ? ? ? ? "
        "C7 05 ? ? ? ? ? ? ? ? 68 00 01 00 00 6A 00 68 ? ? ? ? E8 ? ? ? ? 83 C4 0C",
        "CodePageC3 dispatch initializer");
    if (!initializer) return false;
    const auto firstSlot = ReadDataAddress(initializer + 2, 4 * sizeof(Address));
    return Check(firstSlot && ReadDataAddress(initializer + 12, 4) == firstSlot + 4 &&
                 ReadDataAddress(initializer + 22, 4) == firstSlot + 8 &&
                 ReadDataAddress(initializer + 32, 4) == firstSlot + 12 &&
                 Read<Address>(initializer + 6) == lower.site &&
                 Read<Address>(initializer + 16) == upper.site, "CodePageC3 dispatch entries");
}

bool EngineImage::ResolveParagraphs(const GlyphAddresses& glyphs, ParagraphAddresses& out) const {
    const bool modern = glyphs.layout == FontLayout::V150;
    out.textWidth = FindThunk(FindCode(
        "55 8B EC 83 EC 2C 56 89 4D F4 C7 45 FC 00 00 00 00 C7 45 EC 00 00 00 00 "
        "C7 45 F8 00 00 00 00", "text_width"), "text_width");
    out.putParagraph = FindThunk(FindCode(modern ?
        "55 8B EC 83 EC 58 56 89 4D D4 8B 45 D4 0F BE 08 85 C9 74 ? 0F BF 75 0C 8B 55 D4 "
        "0F BF 82 EA 00 00 00 F3 0F 2A C0 F3 0F 59 45 3C" :
        "55 8B EC 83 EC 58 56 89 4D D4 8B 45 D4 0F BE 08 85 C9 74 ? 0F BF 75 0C 8B 55 D4 "
        "0F BF 42 60 F3 0F 2A C0 F3 0F 59 45 3C", "put_paragraph"), "put_paragraph");
    out.putParagraphAlign = FindThunk(FindCode(paragraphAlign, "put_paragraph_align"), "put_paragraph_align");
    if (!out.textWidth.site || !out.putParagraph.site || !out.putParagraphAlign.site) return false;
    if (modern && !FindInFunction(out.putParagraphAlign.target,
        "8B 85 F4 FD FF FF 0F BF 88 E8 00 00 00 F3 0F 2A C1 F3 0F 59 45 38", "standard font height")) return false;

    out.put = FindCode(
        "55 8B EC 83 EC 68 56 89 4D C8 8B 45 C8 0F BE 08 85 C9 75 ? 66 8B 45 08 E9 ? ? ? ? "
        "8B 55 10 52 8D 4D BC E8 ? ? ? ? 8D 4D BC E8 ? ? ? ? 89 45 98", "Font2D::put");
    out.putRight = FindCode(
        "55 8B EC 83 EC 08 89 4D FC 51 F3 0F 10 45 28 F3 0F 11 04 24 0F B7 45 18 50 6A 00 6A FF "
        "8B 4D 10 51 8B 4D FC E8 ? ? ? ? 0F BF D0 89 55 F8", "Font2D::put_right");
    const auto widthCall = FindInFunction(out.put,
        "E8 ? ? ? ? 0F BF C8 89 4D A0 0F BF 55 18 0F BF 45 08 2B D0 83 C2 01 39 55 A0",
        "Font2D::put width call");
    if (!Check(out.put && out.putRight && widthCall &&
               FollowCall(widthCall) == out.textWidth.target &&
               FollowCall(out.putRight + 36) == out.textWidth.target, "Font2D put width references")) return false;

    const auto lines = FindInFunction(out.textWidth.target,
        "66 89 0D ? ? ? ? C7 45 E4 01 00 00 00 EB ? 8D 4D E8", "text_width line count");
    const auto paragraph = out.putParagraph.target;
    const auto counters = FindInFunction(paragraph,
        "33 C0 66 A3 ? ? ? ? 33 C9 66 89 0D ? ? ? ? 0F BF 55 28 85 D2", "paragraph counters");
    const auto bounds = FindInFunction(paragraph,
        "0F BF 45 10 3B 05 ? ? ? ? 7D ? 0F BF 4D 14 3B 0D ? ? ? ? 7C ? 33 C0", "paragraph bounds");
    const auto highlight = FindInFunction(paragraph,
        "83 7D CC 5F 75 ? 8A 55 FF 80 C2 01 88 55 FF A1 ? ? ? ? 89 45 1C E9 ? ? ? ?",
        "paragraph highlight");
    const auto nextText = FindInFunction(paragraph, modern ?
        "8B 45 B8 A3 ? ? ? ? 8B 4D D4 0F BF 91 EA 00 00 00 0F BF 45 20 03 D0 F3 0F 2A C2 F3 0F 59 45 3C" :
        "8B 45 B8 A3 ? ? ? ? 8B 4D D4 0F BF 51 60 0F BF 45 20 03 D0 F3 0F 2A C2 F3 0F 59 45 3C",
        "paragraph next text");
    const auto nextLine = FindInFunction(paragraph,
        "0F BF C8 03 4D C8 66 89 0D ? ? ? ? 66 8B 15 ? ? ? ? 66 83 C2 01 66 89 15 ? ? ? ? "
        "B8 01 00 00 00 5E 8B E5 5D C2 40 00", "paragraph next line");
    const auto getGlyph = FindInFunction(paragraph,
        "E8 ? ? ? ? 89 45 C4 83 7D C4 00 0F 84 ? ? ? ? 8B 4D C4 0F BF 51 0A", "paragraph glyph lookup");
    const auto drawGlyph = FindInFunction(paragraph,
        "E8 ? ? ? ? 66 8B 4D F4 66 83 C1 01 66 89 4D F4 0F BF 55 F8 03 55 DC 89 55 DC",
        "paragraph glyph draw");
    if (!lines || !counters || !bounds || !highlight || !nextText || !nextLine) return false;
    if (!Check(getGlyph && drawGlyph && FollowCall(getGlyph) == glyphs.getCharInfo.target &&
               FollowCall(drawGlyph) == glyphs.putChar.target, "paragraph glyph calls")) return false;
    out.textWidthLines = ReadDataAddress(lines + 3, 2);
    out.lineCount = ReadDataAddress(counters + 4, 2);
    out.paragraphField = ReadDataAddress(counters + 13, 2);
    out.screenWidth = ReadDataAddress(bounds + 6, 4);
    out.screenHeight = ReadDataAddress(bounds + 18, 4);
    out.highlightColor = Read<Address>(highlight + 16);
    out.nextText = ReadDataAddress(nextText + 4, sizeof(void*));
    out.nextY = ReadDataAddress(nextLine + 9, 2);
    return Check(out.textWidthLines && out.lineCount && out.paragraphField &&
                 out.screenWidth && out.screenHeight && out.screenWidth != out.screenHeight &&
                 constants_.Contains(out.highlightColor, 4) && out.nextText && out.nextY &&
                 out.lineCount == ReadDataAddress(nextLine + 16, 2) &&
                 out.lineCount == ReadDataAddress(nextLine + 27, 2), "paragraph state references");
}

Address EngineImage::FindDbfTable() const {
    const auto conversion = FindCode(
        "0F B6 82 ? ? ? ? 83 F8 3F 74 ? 8B 4D FC 0F B6 11 8B 45 FC 8A 8A ? ? ? ? 88 08",
        "DBF OEM-to-ANSI conversion");
    constexpr uint8_t highBytes[] = {
        0xC7,0xFC,0xE9,0xE2,0xE4,0xE0,0xE5,0xE7,0xEA,0xEB,0xE8,0xEF,0xEE,0xEC,0xC4,0xC5,
        0xC9,0xE6,0xC6,0xF4,0xF6,0xF2,0xFB,0xF9,0xFF,0xD6,0xDC,0xF8,0xA3,0xD8,0xD7,0x83,
        0xE1,0xED,0xF3,0xFA,0xF1,0xD1,0xAA,0xBA,0xBF,0xAE,0xAC,0xBD,0xBC,0xA1,0xAB,0xBB,
        0x3F,0x3F,0x3F,0x3F,0x3F,0xC1,0xC2,0xC0,0xA9,0x3F,0x3F,0x3F,0x3F,0xA2,0xA5,0x3F,
        0x3F,0x3F,0x3F,0x3F,0x3F,0x3F,0xE3,0xC3,0x3F,0x3F,0x3F,0x3F,0x3F,0x3F,0x3F,0xA4,
        0xF0,0xD0,0xCA,0xCB,0xC8,0x27,0xCD,0xCE,0xCF,0x3F,0x3F,0x3F,0x3F,0xA6,0xCC,0x3F,
        0xD3,0xDF,0xD4,0xD2,0xF5,0xD5,0xB5,0xDE,0xFE,0xDA,0xDB,0xD9,0xFD,0xDD,0x3F,0xB4,
        0xB7,0xB1,0x3D,0xBE,0xB6,0xA7,0xF7,0x3F,0xB0,0xA8,0x3F,0xB9,0xB3,0xB2,0x3F,0x3F
    };
    const auto table = ReadDataAddress(conversion + 3, 256);
    if (!Check(table && table == ReadDataAddress(conversion + 23, 256) &&
               std::memcmp(reinterpret_cast<const void*>(table + 128), highBytes, sizeof(highBytes)) == 0,
               "DBF OEM-to-ANSI table")) return 0;
    return table + 128;
}

Address EngineImage::FindOptionLabel(bool frameLimit, Address& draw) const {
    draw = 0;
    const char* name = frameLimit ? "Frame Limit" : "EDGE PANNING";
    const auto label = frameLimit
        ? Find(constants_, "46 72 61 6D 65 20 4C 69 6D 69 74 00", name)
        : Find(constants_, "45 44 47 45 20 50 41 4E 4E 49 4E 47 00", name);
    if (!label) return 0;
    const auto use = frameLimit
        ? FindCode("51 68 ? ? ? ? 8B 55 F8 81 C2 6D 01 00 00 52 8B 45 F4", nullptr)
        : FindCode("8B 45 AC 50 68 ? ? ? ? 8B 4D F4 81 C1 91 00 00 00 51", nullptr);
    if (use) return Check(Read<Address>(use + (frameLimit ? 2 : 5)) == label, name) ? label : 0;
    // 1.50 pushes each label before calculating its scaled height.
    const auto scaled = frameLimit
        ? FindCode("52 68 ? ? ? ? 8B 45 A0 0F BF 48 0E 8B 55 A0 0F BF 42 0A 8D 4C 08 01 "
                   "F3 0F 2A C1 F3 0F 59 05 ? ? ? ? 51 F3 0F 11 04 24 8B 55 F8 81 C2 6D 01 00 00 "
                   "52 8B 45 F4 83 C0 22 50 8B 4D F0 51 E8 ? ? ? ?", "Frame Limit label caller")
        : FindCode("51 68 ? ? ? ? 8B 55 C0 0F BF 42 0E 8B 4D C0 0F BF 51 0A 8D 44 02 01 "
                   "F3 0F 2A C0 F3 0F 59 05 ? ? ? ? 51 F3 0F 11 04 24 8B 4D E4 81 C1 91 00 00 00 "
                   "51 8B 55 E0 83 C2 22 52 8B 45 D0 50 E8 ? ? ? ?", "Edge Panning label caller");
    if (!scaled || !Check(Read<Address>(scaled + 2) == label, name)) return 0;
    draw = FollowCall(scaled + 63);
    return Check(draw != 0, name) ? label : 0;
}

OptionLabels EngineImage::ResolveOptionLabels() const {
    OptionLabels labels;
    Address edgeDraw{}, frameDraw{};
    labels.edgePanning = FindOptionLabel(false, edgeDraw);
    labels.frameLimit = FindOptionLabel(true, frameDraw);
    // The scaled options panel adds a third hardcoded label in 1.50.
    if (!edgeDraw && !frameDraw) return labels;
    if (edgeDraw && frameDraw && !Check(edgeDraw == frameDraw, "option label renderer")) return {};
    const auto zoom = Find(constants_, "5A 4F 4F 4D 20 53 50 45 45 44 00", "ZOOM SPEED");
    const auto use = FindCode(
        "8B 85 7C FF FF FF 50 68 ? ? ? ? B9 39 00 00 00 D1 E1 8B 55 D8 03 4A 15 51 "
        "E8 ? ? ? ? D9 1C 24 8B 45 E4 05 FA 00 00 00 50 8B 4D E0 83 C1 22 51 8B 55 D0 52 "
        "E8 ? ? ? ? 83 C4 18", "Zoom Speed label caller");
    if (Check(zoom && use && Read<Address>(use + 8) == zoom &&
              FollowCall(use + 54) == (edgeDraw ? edgeDraw : frameDraw), "ZOOM SPEED")) {
        labels.zoomSpeed = zoom;
    }
    return labels;
}

} // namespace re2zh

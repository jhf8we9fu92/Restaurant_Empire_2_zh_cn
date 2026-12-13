// From patch/ in an x86 Native Tools prompt, with build/ present:
// cl /std:c++17 /EHsc /Fo:build\ /Fe:build\check_engine.exe tests\check_engine.cpp src\engine_signatures.cpp
// build\check_engine.exe path\to\re2.exe [another.exe ...]
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdio>
#include <cstdarg>
#include <cstring>

#include "../src/engine_signatures.h"

namespace {
using namespace re2zh;

void Log(const char* format, ...) {
    va_list args;
    va_start(args, format);
    std::vprintf(format, args);
    va_end(args);
    std::puts("");
}

bool CheckImage(Address base) {
    EngineImage image;
    if (!image.Open(base, Log)) {
        Log("Unable to read PE image at %X", base);
        return false;
    }
    GlyphAddresses glyphs{};
    ParagraphAddresses paragraphs{};
    EngineBranch lower{}, upper{};
    const bool fonts = image.ResolveGlyphs(glyphs);
    const bool layout = fonts && image.ResolveParagraphs(glyphs, paragraphs);
    const bool casing = image.ResolveCaseConversion(lower, upper);
    const bool dbf = image.FindDbfTable() != 0;
    const auto labels = image.ResolveOptionLabels();
    const bool options = labels.edgePanning && labels.frameLimit &&
                         (glyphs.layout == FontLayout::Legacy || labels.zoomSpeed);
    Log("glyphs=%d paragraphs=%d casing=%d DBF=%d options=%d zoom=%X",
        fonts, layout, casing, dbf, options, labels.zoomSpeed ? labels.zoomSpeed - base : 0);
    if (fonts) {
        Log("RVA lookup=%X draw=%X scaleX=%X scaleY=%X sprite=%X stride=%X",
            glyphs.getCharInfo.target - base, glyphs.putChar.target - base,
            glyphs.scaleX - base, glyphs.scaleY - base, glyphs.drawSprite - base, glyphs.viewportStride);
    }
    if (!(fonts && layout && casing && dbf && options)) return false;

    // A changed viewport must invalidate the entire glyph group, without
    // publishing the partially resolved font hooks. Only the private copy changes.
    EngineImage incompatible;
    if (!incompatible.Open(base, nullptr)) return false;
    auto* push = reinterpret_cast<BYTE*>(glyphs.pushViewport);
    const BYTE saved = *push;
    *push ^= 1;
    GlyphAddresses rejected{};
    const bool accepted = incompatible.ResolveGlyphs(rejected);
    *push = saved;
    const bool skipped = !accepted && !rejected.getCharInfo.site && !rejected.putChar.site;
    Log("Incompatible viewport rejected=%d", skipped);
    return skipped;
}

// SEC_IMAGE_NO_EXECUTE leaves absolute operands at the preferred base. Apply
// the PE32 relocations only to this private, non-executable view.
bool Relocate(BYTE* view) {
    const auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(view);
    const auto nt = reinterpret_cast<const IMAGE_NT_HEADERS32*>(view + dos->e_lfanew);
    if (nt->FileHeader.Machine != IMAGE_FILE_MACHINE_I386 ||
        nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR32_MAGIC) return false;
    const DWORD delta = reinterpret_cast<Address>(view) - nt->OptionalHeader.ImageBase;
    const DWORD size = nt->OptionalHeader.SizeOfImage;
    const auto dir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_BASERELOC];
    if (!dir.Size || dir.VirtualAddress >= size || dir.Size > size - dir.VirtualAddress) return false;
    DWORD old;
    if (!VirtualProtect(view, size, PAGE_WRITECOPY, &old)) return false;
    if (!delta) return true;
    for (DWORD pos = 0; pos < dir.Size;) {
        if (dir.Size - pos < sizeof(IMAGE_BASE_RELOCATION)) return false;
        const auto block = reinterpret_cast<const IMAGE_BASE_RELOCATION*>(view + dir.VirtualAddress + pos);
        const DWORD bytes = block->SizeOfBlock;
        const DWORD page = block->VirtualAddress;
        if (bytes < sizeof(*block) || bytes > dir.Size - pos || page >= size) return false;
        const auto entries = reinterpret_cast<const WORD*>(block + 1);
        for (size_t i = 0; i < (bytes - sizeof(*block)) / sizeof(WORD); ++i) {
            const WORD type = entries[i] >> 12;
            if (type == IMAGE_REL_BASED_ABSOLUTE) continue;
            const DWORD offset = entries[i] & 0xFFF;
            if (type != IMAGE_REL_BASED_HIGHLOW || offset + sizeof(DWORD) > size - page) return false;
            DWORD value;
            std::memcpy(&value, view + page + offset, sizeof(value));
            value += delta;
            std::memcpy(view + page + offset, &value, sizeof(value));
        }
        pos += bytes;
    }
    return true;
}

bool CheckFile(const wchar_t* path) {
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        Log("CreateFile failed: %lu", GetLastError());
        return false;
    }
    HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READONLY | SEC_IMAGE_NO_EXECUTE, 0, 0, nullptr);
    if (!mapping) Log("CreateFileMapping failed: %lu", GetLastError());
    CloseHandle(file);
    if (!mapping) return false;
    void* view = MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, 0);
    if (!view) Log("MapViewOfFile failed: %lu", GetLastError());
    CloseHandle(mapping);
    if (!view) return false;
    const bool ready = Relocate(static_cast<BYTE*>(view));
    if (!ready) Log("PE relocation failed (last error %lu)", GetLastError());
    const bool ok = ready && CheckImage(reinterpret_cast<Address>(view));
    UnmapViewOfFile(view);
    return ok;
}
} // namespace

int wmain(int argc, wchar_t** argv) {
    if (argc < 2) {
        std::puts("Usage: check_engine.exe <re2.exe> [...]");
        return 2;
    }
    bool passed = true;
    for (int i = 1; i < argc; ++i) {
        Log("Checking %ls", argv[i]);
        if (!CheckFile(argv[i])) {
            Log("FAILED: %ls", argv[i]);
            passed = false;
        }
    }
    return passed ? 0 : 1;
}

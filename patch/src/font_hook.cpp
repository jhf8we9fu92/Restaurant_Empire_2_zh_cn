#define _CRT_SECURE_NO_WARNINGS
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <algorithm>
#include <cmath>
#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include <unordered_map>
#include <vector>

#include "cjk_layout.h"
#include "font_hook.h"

namespace re2zh {

namespace {

#ifdef _MSC_VER
#define FASTCALL_CC __fastcall
#define CDECL_CC __cdecl
#else
#define FASTCALL_CC __attribute__((fastcall))
#define CDECL_CC __attribute__((cdecl))
#endif

// ============================================================================
// Verified RVAs for re2.exe (PE TimeDateStamp = 1796107587)
// All addresses are computed at runtime as (g_exeBase + RVA) for ASLR safety.
// ============================================================================
constexpr uint32_t kExpectedTimeDateStamp = 1796107587u;

// Incremental Link Table (ILT) 5-byte JMP thunks (clean atomic 5-byte hook points)
constexpr uintptr_t kRvaIltGetCharInfo  = 0x00003E36; // -> 0x005844A0
constexpr uintptr_t kRvaIltPutChar      = 0x00012B66; // -> 0x00581D80
constexpr uintptr_t kRvaIltToUpperC3    = 0x000053F8; // -> 0x0049EB20
constexpr uintptr_t kRvaIltToLowerC3    = 0x0000236A; // -> 0x0049EB10
constexpr uintptr_t kRvaIltTextWidth    = 0x00017F9E; // -> 0x00582050
constexpr uintptr_t kRvaIltPutParagraph = 0x0000814D; // -> 0x00582D00
constexpr uintptr_t kRvaIltPutParaAlign = 0x0000B690; // -> 0x00583550

// Direct original function RVAs
constexpr uintptr_t kRvaOrigGetCharInfo  = 0x005844A0;
constexpr uintptr_t kRvaOrigPutChar      = 0x00581D80;
constexpr uintptr_t kRvaOrigTextWidth    = 0x00582050;
constexpr uintptr_t kRvaOrigPut          = 0x00582570;
constexpr uintptr_t kRvaOrigPutRight     = 0x00582AC0;
constexpr uintptr_t kRvaOrigPutParagraph = 0x00582D00;
constexpr uintptr_t kRvaOrigPutParaAlign = 0x00583550;

// Font2D static layout state & globals
constexpr uintptr_t kRvaHighlightColor   = 0x009B3100; // VA 0x00DB3100 (0xFF00CCFF)
constexpr uintptr_t kRvaScreenWidth      = 0x00BFE8B4; // VA 0x00FFE8B4
constexpr uintptr_t kRvaScreenHeight     = 0x00BFE8B8; // VA 0x00FFE8B8
constexpr uintptr_t kRvaTextWidthLines   = 0x00DE90D8; // VA 0x011E90D8
constexpr uintptr_t kRvaParaNextTextPtr  = 0x00DE90DC; // VA 0x011E90DC
constexpr uintptr_t kRvaParaNextTextY    = 0x00DE90E0; // VA 0x011E90E0
constexpr uintptr_t kRvaParaLineCount    = 0x00DE90E4; // VA 0x011E90E4
constexpr uintptr_t kRvaParaFieldE8      = 0x00DE90E8; // VA 0x011E90E8

// Engine global objects & helper functions
constexpr uintptr_t kRvaTexMgrObj       = 0x00D5F20C;
constexpr uintptr_t kRvaTexMgrAlloc     = 0x0055CF80;
constexpr uintptr_t kRvaTexMgrFree      = 0x0055D510;
constexpr uintptr_t kRvaTex2DCreate     = 0x005577C0;

constexpr uintptr_t kRvaRender2DObj     = 0x00D6D7C0;
constexpr uintptr_t kRvaRender2DDrawSpr = 0x00592FD0;

constexpr uintptr_t kRvaVpStackObj      = 0x00DE92F0;
constexpr uintptr_t kRvaVpStackCount    = 0x00DE9461;
constexpr uintptr_t kRvaVpStackBaseVp   = 0x00DE92F9; // default viewport (when count <= 0)
constexpr uintptr_t kRvaVpStackRawVp    = 0x00DE931D; // 1:1 physical pixel viewport
constexpr uintptr_t kRvaVpStackArr      = 0x00DE9341; // pushed viewports array, stride 0x24
constexpr uintptr_t kRvaVpScaleX        = 0x005869A0;
constexpr uintptr_t kRvaVpScaleY        = 0x00586A40;
constexpr uintptr_t kRvaVpPush          = 0x005866D0;
constexpr uintptr_t kRvaVpPop           = 0x00586730;

constexpr uintptr_t kRvaD3DDevicePtr    = 0x00D54BB0;

// CP850 -> Windows-1252 lookup table in .data used by DBF loader (0x8B7AF0, base 0x00EA00C0, hi bytes +0x80)
constexpr uintptr_t kRvaOemToAnsiHiTbl  = 0x00AA0140;

// Hardcoded option labels in .rdata (GameOptionVideo.cpp / GameOptionInput.cpp)
constexpr uintptr_t kRvaStrEdgePanning  = 0x009BFFF8; // "EDGE PANNING" (12 + NUL)
constexpr uintptr_t kRvaStrFrameLimit   = 0x009C01B4; // "Frame Limit"  (11 + NUL)

// ============================================================================
// Minimal D3D9 COM vtable definitions (avoids external DirectX SDK dependency)
// ============================================================================
struct D3DLockedRect {
    INT Pitch;
    void* pBits;
};

struct IDirect3DSurface9Lite;
struct IDirect3DTexture9Lite;

struct IDirect3DSurface9Vtbl {
    void* QueryInterface;
    void* AddRef;
    ULONG(WINAPI* Release)(IDirect3DSurface9Lite* self);               // +0x08
    void* GetDevice;
    void* SetPrivateData;
    void* GetPrivateData;
    void* FreePrivateData;
    void* SetPriority;
    void* GetPriority;
    void* PreLoad;
    void* GetType;
    void* GetContainer;
    void* GetDesc;
    HRESULT(WINAPI* LockRect)(
        IDirect3DSurface9Lite* self,
        D3DLockedRect* pLockedRect,
        const RECT* pRect,
        DWORD Flags);                                                   // +0x34
    HRESULT(WINAPI* UnlockRect)(IDirect3DSurface9Lite* self);           // +0x38
};

struct IDirect3DSurface9Lite {
    IDirect3DSurface9Vtbl* lpVtbl;
};

struct IDirect3DTexture9Vtbl {
    void* slots[18];                                                    // 0x00..0x44
    HRESULT(WINAPI* GetSurfaceLevel)(
        IDirect3DTexture9Lite* self,
        UINT Level,
        IDirect3DSurface9Lite** ppSurfaceLevel);                        // +0x48
};

struct IDirect3DTexture9Lite {
    IDirect3DTexture9Vtbl* lpVtbl;
};

// ============================================================================
// Verified Engine Struct Layouts
// ============================================================================
#pragma pack(push, 1)
struct FontInfo {
    int16_t  offset_y;   // +0x00
    uint16_t src_x1;     // +0x02
    uint16_t src_y1;     // +0x04
    uint16_t src_x2;     // +0x06
    uint16_t src_y2;     // +0x08
    int16_t  width;      // +0x0A
    int16_t  height;     // +0x0C
    uint32_t char_code;  // +0x0E
    uint32_t field_12;   // +0x12
    uint32_t field_16;   // +0x16
};
static_assert(sizeof(FontInfo) == 0x1A, "FontInfo must be 26 bytes");

struct Font2D {
    uint8_t  init_flag;       // +0x00
    char     name[37];        // +0x01
    void*    texture;         // +0x26
    char     raster_face[32]; // +0x2A
    int16_t  raster_size;     // +0x4A
    int16_t  raster_style;    // +0x4C (bit0=bold, bit1=outline, bit2=shadow)
    void*    font_raster;     // +0x4E
    float    failed_scale;    // +0x52
    uint16_t first_char;      // +0x56
    uint16_t last_char;       // +0x58
    int16_t  max_char_width;  // +0x5A
    int16_t  max_char_height; // +0x5C
    int16_t  std_font_height; // +0x5E
    int16_t  font_height;     // +0x60
    int16_t  space_width;     // +0x62
    int16_t  inter_char_sp;   // +0x64
    int16_t  shrink_width;    // +0x66
    FontInfo* font_info_arr;  // +0x68
    int16_t  char_count;      // +0x6C
};
#pragma pack(pop)

// ============================================================================
// Engine Function Typedefs (portable x86 __thiscall via __fastcall + dummy edx)
// ============================================================================
using FnGetCharInfo = FontInfo*(FASTCALL_CC*)(Font2D* self, void* edx, uint16_t ch);
using FnPutChar = void(FASTCALL_CC*)(
    Font2D* self, void* edx,
    uint16_t ch,
    int16_t x,
    int16_t y_line_top,
    int16_t y_draw,
    int16_t w,
    int16_t h,
    FontInfo* fontInfo,
    uint32_t color,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3);

using FnTextWidth = int16_t(FASTCALL_CC*)(
    Font2D* self, void* edx,
    const char* textPtr,
    int16_t maxChars,
    int16_t maxWidth,
    int16_t forceUpper,
    float scaleX);

using FnPut = int16_t(FASTCALL_CC*)(
    Font2D* self, void* edx,
    int16_t x,
    int16_t y,
    const char* textPtr,
    uint32_t color,
    int16_t x2,
    int16_t forceUpper,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3,
    float scaleX,
    float scaleY);

using FnPutRight = int16_t(FASTCALL_CC*)(
    Font2D* self, void* edx,
    int16_t x2,
    int16_t y,
    const char* textPtr,
    uint32_t color,
    int16_t forceUpper,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3,
    float scaleX,
    float scaleY);

using FnPutParagraph = int(FASTCALL_CC*)(
    Font2D* self, void* edx,
    int16_t x1,
    int16_t y1,
    int16_t x2,
    int16_t y2,
    const char* textPtr,
    uint32_t color,
    int16_t lineSpace,
    int16_t startLine,
    int16_t dispFlag,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3,
    float scaleX,
    float scaleY,
    int8_t parseHighlight,
    int16_t maxDispChar);

using FnPutParagraphAlign = void(FASTCALL_CC*)(
    Font2D* self, void* edx,
    int16_t x1,
    int16_t y1,
    int16_t x2,
    int16_t y2,
    const char* textPtr,
    uint32_t color,
    int16_t lineSpace,
    int16_t forceUpper,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3,
    float scaleX,
    float scaleY,
    int8_t align);

using FnTexMgrAlloc = void*(FASTCALL_CC*)(void* texMgr, void* edx);
using FnTexMgrFree  = void(FASTCALL_CC*)(void* texMgr, void* edx, void* tex);
using FnTex2DCreate = int(FASTCALL_CC*)(
    void* tex, void* edx,
    int width, int height, int mipLevels, int format, int pool);

using FnRender2DDrawSprite = int(FASTCALL_CC*)(
    void* render2d, void* edx,
    uint16_t dstX1, uint16_t dstY1,
    int16_t dstX2, int16_t dstY2,
    uint32_t color, void* texture,
    uint16_t flag1, uint16_t flag2, uint16_t flag3,
    uint16_t srcX1, uint16_t srcY1, uint16_t srcX2, uint16_t srcY2,
    int p14, int p15, float p16);

using FnVpScale = int16_t(FASTCALL_CC*)(void* vpStack, void* edx, int coord);
using FnVpPush  = int8_t(FASTCALL_CC*)(void* vpStack, void* edx, void* vp);
using FnVpPop   = void(FASTCALL_CC*)(void* vpStack, void* edx);

// ============================================================================
// Globals & Configuration
// ============================================================================
struct Config {
    wchar_t fontFace[64] = L"Microsoft YaHei";
    float   sizeScale    = 1.0f;
    int     minLogicalPx = 11;
    int     yOffsetAdj   = 0;
    bool    enableLog    = true;
    bool    forceOutline = false;
    bool    cjkWordWrap  = true;
};

uintptr_t g_exeBase = 0;
Config    g_cfg;
FILE*     g_logFile = nullptr;
CRITICAL_SECTION g_lock;
bool      g_lockInit = false;

FnGetCharInfo        g_origGetCharInfo = nullptr;
FnPutChar            g_origPutChar     = nullptr;
FnTextWidth          g_origTextWidth   = nullptr;
FnPut                g_origPut         = nullptr;
FnPutRight           g_origPutRight    = nullptr;
FnPutParagraph       g_origPutPara     = nullptr;
FnPutParagraphAlign  g_origPutParaAlign= nullptr;
FnTexMgrAlloc        g_texMgrAlloc     = nullptr;
FnTexMgrFree         g_texMgrFree      = nullptr;
FnTex2DCreate        g_tex2DCreate     = nullptr;
FnRender2DDrawSprite g_render2DDrawSpr = nullptr;
FnVpScale            g_vpScaleX        = nullptr;
FnVpScale            g_vpScaleY        = nullptr;
FnVpPush             g_vpPush          = nullptr;
FnVpPop              g_vpPop           = nullptr;

void Log(const char* fmt, ...) {
    if (!g_cfg.enableLog || !g_logFile) {
        return;
    }
    va_list args;
    va_start(args, fmt);
    vfprintf(g_logFile, fmt, args);
    fprintf(g_logFile, "\n");
    fflush(g_logFile);
    va_end(args);
}

void LoadConfig() {
    wchar_t iniPath[MAX_PATH] = {};
    GetModuleFileNameW(nullptr, iniPath, MAX_PATH);
    wchar_t* slash = wcsrchr(iniPath, L'\\');
    if (slash) {
        lstrcpyW(slash + 1, L"re2_zh_cn.ini");
    } else {
        lstrcpyW(iniPath, L"re2_zh_cn.ini");
    }

    GetPrivateProfileStringW(L"Font", L"FaceName", L"Microsoft YaHei",
                             g_cfg.fontFace, 64, iniPath);

    wchar_t scaleStr[32] = {};
    GetPrivateProfileStringW(L"Font", L"SizeScale", L"1.0", scaleStr, 32, iniPath);
    float sc = static_cast<float>(_wtof(scaleStr));
    if (sc >= 0.5f && sc <= 2.0f) {
        g_cfg.sizeScale = sc;
    }

    g_cfg.minLogicalPx = GetPrivateProfileIntW(L"Font", L"MinLogicalPx", 11, iniPath);
    g_cfg.yOffsetAdj   = GetPrivateProfileIntW(L"Font", L"YOffsetAdj", 0, iniPath);
    g_cfg.enableLog    = GetPrivateProfileIntW(L"Debug", L"EnableLog", 1, iniPath) != 0;
    g_cfg.forceOutline = GetPrivateProfileIntW(L"Font", L"ForceOutline", 0, iniPath) != 0;
    g_cfg.cjkWordWrap  = GetPrivateProfileIntW(L"Font", L"CjkWordWrap", 1, iniPath) != 0;

    if (g_cfg.enableLog) {
        wchar_t logPath[MAX_PATH] = {};
        GetModuleFileNameW(nullptr, logPath, MAX_PATH);
        wchar_t* ls = wcsrchr(logPath, L'\\');
        if (ls) {
            lstrcpyW(ls + 1, L"re2_zh_cn.log");
        } else {
            lstrcpyW(logPath, L"re2_zh_cn.log");
        }
        g_logFile = _wfopen(logPath, L"w");
    }
}

// ============================================================================
// Viewport Scale Helper (mirrors Font2D::ensure_raster at 0x981A88)
// ============================================================================
float GetCurrentViewportScale() {
    int count = *reinterpret_cast<int*>(g_exeBase + kRvaVpStackCount);
    uintptr_t vpAddr = (count > 0)
        ? (g_exeBase + kRvaVpStackArr + static_cast<uintptr_t>(count - 1) * 0x24)
        : (g_exeBase + kRvaVpStackBaseVp);
    float s = *reinterpret_cast<float*>(vpAddr);
    if (s <= 0.1f || s > 8.0f) {
        return 1.0f;
    }
    return s;
}

bool ContainsAsciiICase(const char* haystack, const char* needle) {
    if (!haystack || !needle) return false;
    size_t nlen = std::strlen(needle);
    for (const char* p = haystack; *p; ++p) {
        size_t i = 0;
        while (i < nlen && p[i]) {
            char a = p[i];
            char b = needle[i];
            if (a >= 'A' && a <= 'Z') a = static_cast<char>(a + 32);
            if (b >= 'A' && b <= 'Z') b = static_cast<char>(b + 32);
            if (a != b) break;
            ++i;
        }
        if (i == nlen) return true;
    }
    return false;
}

struct FontVisualSpec {
    int logicalPx;
    int styleFlags; // bit0=bold, bit1=outline, bit2=shadow
};

FontVisualSpec DeriveFontSpec(Font2D* font) {
    FontVisualSpec spec{};
    if (!font) {
        spec.logicalPx = 12;
        spec.styleFlags = 0;
        return spec;
    }

    int px = font->raster_size;
    if (px <= 0) {
        // Non-Verdana bitmap fonts (e.g., font_futura_14_bold, CC_large_font)
        if (font->font_height > 0) {
            px = static_cast<int>(std::lround(font->font_height * 0.85f));
        } else if (font->max_char_height > 0) {
            px = static_cast<int>(std::lround(font->max_char_height * 0.85f));
        } else {
            px = 12;
        }
    }
    px = static_cast<int>(std::lround(px * g_cfg.sizeScale));
    if (px < g_cfg.minLogicalPx) px = g_cfg.minLogicalPx;
    if (px > 48) px = 48;
    spec.logicalPx = px;

    int style = 0;
    if (font->raster_face[0] != '\0') {
        style = font->raster_style;
    } else {
        if (ContainsAsciiICase(font->name, "bold") || ContainsAsciiICase(font->name, "xblk") ||
            ContainsAsciiICase(font->name, "impact") || ContainsAsciiICase(font->name, "large")) {
            style |= 1;
        }
        if (ContainsAsciiICase(font->name, "outline")) {
            style |= 2;
        }
        if (ContainsAsciiICase(font->name, "shadow")) {
            style |= 4;
        }
    }
    if (g_cfg.forceOutline) {
        style |= 2;
    }
    spec.styleFlags = style;
    return spec;
}

// ============================================================================
// Dynamic CJK Glyph Atlas (GDI -> D3D9 D3DPOOL_MANAGED A8R8G8B8 Texture2D)
// ============================================================================
constexpr int kAtlasSize = 2048;

struct CachedGlyph {
    uint16_t srcX1;
    uint16_t srcY1;
    uint16_t srcX2;
    uint16_t srcY2;
    int16_t  physW;
    int16_t  physH;
    int16_t  physOffsetY; // top offset relative to scaled y_line_top
    int16_t  logicalAdvW;
    int16_t  logicalH;
    bool     valid;
};

struct GlyphKey {
    uint16_t code;      // GBK 2-byte code (b0<<8 | b1)
    uint16_t physPx;    // rasterized pixel height
    uint8_t  style;     // bold/outline/shadow bits
    uint8_t  scaleQ4;   // quantized viewport scale (scale * 16)

    bool operator==(const GlyphKey& o) const {
        return code == o.code && physPx == o.physPx &&
               style == o.style && scaleQ4 == o.scaleQ4;
    }
};

struct GlyphKeyHash {
    size_t operator()(const GlyphKey& k) const {
        uint64_t v = (static_cast<uint64_t>(k.code)) |
                     (static_cast<uint64_t>(k.physPx) << 16) |
                     (static_cast<uint64_t>(k.style) << 32) |
                     (static_cast<uint64_t>(k.scaleQ4) << 40);
        v ^= (v >> 33);
        v *= 0xff51afd7ed558ccdULL;
        v ^= (v >> 33);
        return static_cast<size_t>(v);
    }
};

struct HFontKey {
    uint16_t physPx;
    uint8_t  bold;
    bool operator==(const HFontKey& o) const { return physPx == o.physPx && bold == o.bold; }
};

struct HFontKeyHash {
    size_t operator()(const HFontKey& k) const {
        return (static_cast<size_t>(k.physPx) << 1) | k.bold;
    }
};

class CjkGlyphAtlas {
public:
    void Shutdown() {
        for (auto& kv : hfonts_) {
            if (kv.second) DeleteObject(kv.second);
        }
        hfonts_.clear();
        if (dibBmp_) {
            if (memDc_ && oldBmp_) SelectObject(memDc_, oldBmp_);
            DeleteObject(dibBmp_);
            dibBmp_ = nullptr;
            dibBits_ = nullptr;
        }
        if (memDc_) {
            DeleteDC(memDc_);
            memDc_ = nullptr;
        }
        cache_.clear();
        // Do not manually free engine Texture2D on DLL_PROCESS_DETACH because
        // the game's D3D device/texture manager may already be torn down.
        atlasTex_ = nullptr;
        d3dDeviceAtCreate_ = nullptr;
    }

    const CachedGlyph* GetOrRasterize(Font2D* font, uint16_t gbkCode) {
        void* curDev = *reinterpret_cast<void**>(g_exeBase + kRvaD3DDevicePtr);
        if (!curDev) {
            return nullptr;
        }
        if (curDev != d3dDeviceAtCreate_) {
            ResetAtlasForNewDevice(curDev);
        }
        if (!atlasTex_ && !CreateAtlasTexture()) {
            return nullptr;
        }

        const float scale = GetCurrentViewportScale();
        const FontVisualSpec spec = DeriveFontSpec(font);
        const int physPx = std::clamp(static_cast<int>(std::lround(spec.logicalPx * scale)), 10, 96);
        const uint8_t scaleQ4 = static_cast<uint8_t>(std::clamp(static_cast<int>(std::lround(scale * 16.0f)), 4, 255));

        GlyphKey key{gbkCode, static_cast<uint16_t>(physPx), static_cast<uint8_t>(spec.styleFlags & 7), scaleQ4};
        auto it = cache_.find(key);
        if (it != cache_.end()) {
            return it->second.valid ? &it->second : nullptr;
        }

        CachedGlyph g = RasterizeAndUpload(font, gbkCode, spec, physPx, scale);
        auto [insIt, _] = cache_.emplace(key, g);
        return insIt->second.valid ? &insIt->second : nullptr;
    }

    void* AtlasTexture() const { return atlasTex_; }

private:
    void ResetAtlasForNewDevice(void* newDev) {
        cache_.clear();
        atlasTex_ = nullptr;
        d3dDeviceAtCreate_ = newDev;
        penX_ = 1;
        penY_ = 1;
        rowH_ = 0;
        Log("[Atlas] Reset for D3D device %p", newDev);
    }

    bool CreateAtlasTexture() {
        void* texMgr = reinterpret_cast<void*>(g_exeBase + kRvaTexMgrObj);
        void* tex = g_texMgrAlloc(texMgr, nullptr);
        if (!tex) {
            Log("[Atlas] TextureManager::alloc failed");
            return false;
        }
        // format=11 (D3DFMT_A8R8G8B8), pool=1 (D3DPOOL_MANAGED), mipLevels=1
        int ok = g_tex2DCreate(tex, nullptr, kAtlasSize, kAtlasSize, 1, 11, 1);
        if (!ok) {
            Log("[Atlas] Texture2D::create(%dx%d) failed", kAtlasSize, kAtlasSize);
            g_texMgrFree(texMgr, nullptr, tex);
            return false;
        }

        // Clear texture to fully transparent black
        IDirect3DTexture9Lite* d3dTex = *reinterpret_cast<IDirect3DTexture9Lite**>(
            reinterpret_cast<uint8_t*>(tex) + 0x78);
        if (!d3dTex) {
            Log("[Atlas] IDirect3DTexture9 pointer at +0x78 is null");
            g_texMgrFree(texMgr, nullptr, tex);
            return false;
        }

        IDirect3DSurface9Lite* surf = nullptr;
        if (SUCCEEDED(d3dTex->lpVtbl->GetSurfaceLevel(d3dTex, 0, &surf)) && surf) {
            D3DLockedRect lr{};
            if (SUCCEEDED(surf->lpVtbl->LockRect(surf, &lr, nullptr, 0)) && lr.pBits) {
                for (int y = 0; y < kAtlasSize; ++y) {
                    std::memset(reinterpret_cast<uint8_t*>(lr.pBits) + y * lr.Pitch, 0, kAtlasSize * 4);
                }
                surf->lpVtbl->UnlockRect(surf);
            }
            surf->lpVtbl->Release(surf);
        }

        atlasTex_ = tex;
        penX_ = 1;
        penY_ = 1;
        rowH_ = 0;
        Log("[Atlas] Created %dx%d managed A8R8G8B8 atlas tex=%p d3dTex=%p", kAtlasSize, kAtlasSize, tex, d3dTex);
        return true;
    }

    bool EnsureScratchDib(int needW, int needH) {
        if (!memDc_) {
            memDc_ = CreateCompatibleDC(nullptr);
            if (!memDc_) return false;
            SetBkMode(memDc_, TRANSPARENT);
            SetTextColor(memDc_, RGB(255, 255, 255));
            SetTextAlign(memDc_, TA_LEFT | TA_TOP);
        }
        if (dibBmp_ && dibW_ >= needW && dibH_ >= needH) {
            return true;
        }
        if (dibBmp_) {
            SelectObject(memDc_, oldBmp_);
            DeleteObject(dibBmp_);
            dibBmp_ = nullptr;
            dibBits_ = nullptr;
        }
        int w = std::max(128, needW);
        int h = std::max(128, needH);
        BITMAPINFO bmi{};
        bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        bmi.bmiHeader.biWidth = w;
        bmi.bmiHeader.biHeight = -h; // top-down
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = BI_RGB;

        void* bits = nullptr;
        dibBmp_ = CreateDIBSection(memDc_, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!dibBmp_ || !bits) {
            return false;
        }
        oldBmp_ = SelectObject(memDc_, dibBmp_);
        dibBits_ = reinterpret_cast<uint32_t*>(bits);
        dibW_ = w;
        dibH_ = h;
        return true;
    }

    HFONT GetOrCreateHFont(int physPx, bool bold) {
        HFontKey k{static_cast<uint16_t>(physPx), static_cast<uint8_t>(bold ? 1 : 0)};
        auto it = hfonts_.find(k);
        if (it != hfonts_.end()) return it->second;

        HFONT hf = CreateFontW(
            -physPx,
            0, 0, 0,
            bold ? FW_BOLD : FW_NORMAL,
            FALSE, FALSE, FALSE,
            GB2312_CHARSET,
            OUT_TT_PRECIS,
            CLIP_DEFAULT_PRECIS,
            ANTIALIASED_QUALITY,
            DEFAULT_PITCH | FF_DONTCARE,
            g_cfg.fontFace);
        hfonts_.emplace(k, hf);
        return hf;
    }

    CachedGlyph RasterizeAndUpload(Font2D* font, uint16_t gbkCode, const FontVisualSpec& spec, int physPx, float scale) {
        CachedGlyph out{};
        out.valid = false;

        // Decode GBK 2-byte character to UTF-16
        char mb[3] = {
            static_cast<char>((gbkCode >> 8) & 0xFF),
            static_cast<char>(gbkCode & 0xFF),
            '\0'
        };
        wchar_t wc[4] = {};
        int wlen = MultiByteToWideChar(936, 0, mb, 2, wc, 4);
        if (wlen <= 0) {
            wc[0] = L'?';
            wlen = 1;
        }

        const bool bold    = (spec.styleFlags & 1) != 0;
        const bool outline = (spec.styleFlags & 2) != 0;
        const bool shadow  = (spec.styleFlags & 4) != 0;
        const int outlineR = outline ? std::max(1, static_cast<int>(std::lround(scale))) : 0;
        const int shadowD  = shadow  ? std::max(1, static_cast<int>(std::lround(scale))) : 0;
        const int pad      = outlineR + shadowD + 2;

        HFONT hf = GetOrCreateHFont(physPx, bold);
        if (!hf) return out;
        if (!EnsureScratchDib(physPx + pad * 2 + 16, physPx + pad * 2 + 16)) return out;

        HGDIOBJ prevFont = SelectObject(memDc_, hf);

        SIZE textSz{};
        GetTextExtentPoint32W(memDc_, wc, wlen, &textSz);
        TEXTMETRICW tm{};
        GetTextMetricsW(memDc_, &tm);

        const int cellW = std::min(dibW_, static_cast<int>(textSz.cx) + pad * 2 + 4);
        const int cellH = std::min(dibH_, static_cast<int>(std::max<LONG>(textSz.cy, tm.tmHeight)) + pad * 2 + 4);
        if (cellW <= 0 || cellH <= 0) {
            SelectObject(memDc_, prevFont);
            return out;
        }

        // Clear only the scratch cell region
        for (int y = 0; y < cellH; ++y) {
            std::memset(dibBits_ + y * dibW_, 0, static_cast<size_t>(cellW) * 4);
        }

        TextOutW(memDc_, pad, pad, wc, wlen);
        GdiFlush();
        SelectObject(memDc_, prevFont);

        // Extract foreground alpha mask from DIB green channel
        std::vector<uint8_t> fg(static_cast<size_t>(cellW) * cellH, 0);
        for (int y = 0; y < cellH; ++y) {
            const uint32_t* row = dibBits_ + y * dibW_;
            for (int x = 0; x < cellW; ++x) {
                fg[static_cast<size_t>(y) * cellW + x] = static_cast<uint8_t>((row[x] >> 8) & 0xFF);
            }
        }

        // Composite ARGB pixels using Enlight's exact FontRaster formula (0x9888f0..0x988975)
        std::vector<uint32_t> argb(static_cast<size_t>(cellW) * cellH, 0);
        int minX = cellW, minY = cellH, maxX = -1, maxY = -1;

        for (int y = 0; y < cellH; ++y) {
            for (int x = 0; x < cellW; ++x) {
                uint8_t fgA = fg[static_cast<size_t>(y) * cellW + x];
                uint8_t bgA = 0;

                if (outlineR > 0) {
                    for (int dy = -outlineR; dy <= outlineR; ++dy) {
                        int sy = y + dy;
                        if (sy < 0 || sy >= cellH) continue;
                        for (int dx = -outlineR; dx <= outlineR; ++dx) {
                            int sx = x + dx;
                            if (sx < 0 || sx >= cellW) continue;
                            uint8_t v = fg[static_cast<size_t>(sy) * cellW + sx];
                            if (v > bgA) bgA = v;
                        }
                    }
                }
                if (shadowD > 0) {
                    int sx = x - shadowD;
                    int sy = y - shadowD;
                    if (sx >= 0 && sx < cellW && sy >= 0 && sy < cellH) {
                        uint8_t sv = fg[static_cast<size_t>(sy) * cellW + sx];
                        if (sv > bgA) bgA = sv;
                    }
                }

                uint8_t outA = (fgA > bgA) ? fgA : bgA;
                if (outA > 0) {
                    uint32_t gray = (static_cast<uint32_t>(fgA) * 255u) / outA;
                    argb[static_cast<size_t>(y) * cellW + x] =
                        (static_cast<uint32_t>(outA) << 24) | (gray << 16) | (gray << 8) | gray;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        // Handle blank/full-width space glyph (e.g. 0xA1A1)
        if (maxX < minX || maxY < minY) {
            out.physW = 0;
            out.physH = 0;
            out.physOffsetY = 0;
            out.logicalAdvW = static_cast<int16_t>(std::max(1, static_cast<int>(std::ceil(textSz.cx / scale))));
            out.logicalH = static_cast<int16_t>(spec.logicalPx);
            out.valid = true;
            return out;
        }

        const int gw = maxX - minX + 1;
        const int gh = maxY - minY + 1;

        // Allocate rect in atlas (1px gutter between glyphs)
        if (penX_ + gw + 1 >= kAtlasSize) {
            penX_ = 1;
            penY_ += rowH_ + 1;
            rowH_ = 0;
        }
        if (penY_ + gh + 1 >= kAtlasSize) {
            // Simple full-atlas reset if 2048x2048 ever fills up (~6,000+ glyphs)
            Log("[Atlas] Atlas full (%zu glyphs), resetting atlas", cache_.size());
            cache_.clear();
            penX_ = 1;
            penY_ = 1;
            rowH_ = 0;
        }

        const int dstX = penX_;
        const int dstY = penY_;
        penX_ += gw + 1;
        if (gh > rowH_) rowH_ = gh;

        // Partial LockRect upload to D3D9 managed texture
        IDirect3DTexture9Lite* d3dTex = *reinterpret_cast<IDirect3DTexture9Lite**>(
            reinterpret_cast<uint8_t*>(atlasTex_) + 0x78);
        IDirect3DSurface9Lite* surf = nullptr;
        if (FAILED(d3dTex->lpVtbl->GetSurfaceLevel(d3dTex, 0, &surf)) || !surf) {
            return out;
        }

        RECT lockRc{dstX, dstY, dstX + gw, dstY + gh};
        D3DLockedRect lr{};
        if (SUCCEEDED(surf->lpVtbl->LockRect(surf, &lr, &lockRc, 0)) && lr.pBits) {
            for (int y = 0; y < gh; ++y) {
                std::memcpy(
                    reinterpret_cast<uint8_t*>(lr.pBits) + y * lr.Pitch,
                    &argb[static_cast<size_t>(minY + y) * cellW + minX],
                    static_cast<size_t>(gw) * 4);
            }
            surf->lpVtbl->UnlockRect(surf);
        } else {
            surf->lpVtbl->Release(surf);
            return out;
        }
        surf->lpVtbl->Release(surf);

        // Compute vertical baseline alignment matching Font2D line height
        int linePhysH = static_cast<int>(std::lround((font && font->font_height > 0 ? font->font_height : spec.logicalPx) * scale));
        int baseTop = (linePhysH - static_cast<int>(tm.tmHeight)) / 2;
        int physOffY = baseTop + (minY - pad) + static_cast<int>(std::lround(g_cfg.yOffsetAdj * scale));

        out.srcX1 = static_cast<uint16_t>(dstX);
        out.srcY1 = static_cast<uint16_t>(dstY);
        out.srcX2 = static_cast<uint16_t>(dstX + gw - 1);
        out.srcY2 = static_cast<uint16_t>(dstY + gh - 1);
        out.physW = static_cast<int16_t>(gw);
        out.physH = static_cast<int16_t>(gh);
        out.physOffsetY = static_cast<int16_t>(physOffY);

        int advPhys = std::max<int>(static_cast<int>(textSz.cx) + outlineR, gw);
        out.logicalAdvW = static_cast<int16_t>(std::max(1, static_cast<int>(std::ceil(advPhys / scale))));
        out.logicalH = static_cast<int16_t>(std::max(1, static_cast<int>(std::ceil(gh / scale))));
        out.valid = true;
        return out;
    }

    void* atlasTex_ = nullptr;
    void* d3dDeviceAtCreate_ = nullptr;
    int penX_ = 1;
    int penY_ = 1;
    int rowH_ = 0;

    HDC memDc_ = nullptr;
    HBITMAP dibBmp_ = nullptr;
    HGDIOBJ oldBmp_ = nullptr;
    uint32_t* dibBits_ = nullptr;
    int dibW_ = 0;
    int dibH_ = 0;

    std::unordered_map<HFontKey, HFONT, HFontKeyHash> hfonts_;
    std::unordered_map<GlyphKey, CachedGlyph, GlyphKeyHash> cache_;
};

CjkGlyphAtlas g_atlas;

// Ring buffer of temporary FontInfo structs returned by Hook_GetCharInfo
// (Callers read width/height/offset_y immediately and pass the pointer to put_char)
constexpr size_t kTempInfoSlots = 64;
FontInfo g_tempInfos[kTempInfoSlots];
size_t   g_tempInfoIdx = 0;

// ============================================================================
// Hook Implementations
// ============================================================================

// Fix Case-3 DBCS toupper bug (original 0x89EB20 unconditionally did `ch - 0x20`!)
int CDECL_CC Hook_ToUpperCase3(int ch) {
    if (ch >= 'a' && ch <= 'z') {
        return ch - 0x20;
    }
    return ch;
}

int CDECL_CC Hook_ToLowerCase3(int ch) {
    if (ch >= 'A' && ch <= 'Z') {
        return ch + 0x20;
    }
    return ch;
}

FontInfo* FASTCALL_CC Hook_GetCharInfo(Font2D* self, void* /*edx*/, uint16_t ch) {
    if (ch <= 0xFF) {
        return g_origGetCharInfo(self, nullptr, ch);
    }

    EnterCriticalSection(&g_lock);
    const CachedGlyph* g = g_atlas.GetOrRasterize(self, ch);
    FontInfo* info = nullptr;
    if (g) {
        info = &g_tempInfos[g_tempInfoIdx];
        g_tempInfoIdx = (g_tempInfoIdx + 1) % kTempInfoSlots;
        std::memset(info, 0, sizeof(FontInfo));
        info->offset_y  = 0;
        info->src_x1    = g->srcX1;
        info->src_y1    = g->srcY1;
        info->src_x2    = g->srcX2;
        info->src_y2    = g->srcY2;
        info->width     = g->logicalAdvW;
        info->height    = g->logicalH;
        info->char_code = ch;
    }
    LeaveCriticalSection(&g_lock);
    return info;
}

void FASTCALL_CC Hook_PutChar(
    Font2D* self, void* /*edx*/,
    uint16_t ch,
    int16_t x,
    int16_t y_line_top,
    int16_t y_draw,
    int16_t w,
    int16_t h,
    FontInfo* fontInfo,
    uint32_t color,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3) {
    if (ch <= 0xFF) {
        g_origPutChar(self, nullptr, ch, x, y_line_top, y_draw, w, h, fontInfo, color, flag1, flag2, flag3);
        return;
    }

    EnterCriticalSection(&g_lock);
    const CachedGlyph* g = g_atlas.GetOrRasterize(self, ch);
    void* atlasTex = g_atlas.AtlasTexture();
    if (!g || !atlasTex || g->physW <= 0 || g->physH <= 0) {
        LeaveCriticalSection(&g_lock);
        return;
    }

    CachedGlyph glyphCopy = *g;
    LeaveCriticalSection(&g_lock);

    // Draw at crisp 1:1 physical resolution (mirrors Font2D::put_char raster path at 0x981E20..0x981F38)
    void* vpStack  = reinterpret_cast<void*>(g_exeBase + kRvaVpStackObj);
    void* rawVp    = reinterpret_cast<void*>(g_exeBase + kRvaVpStackRawVp);
    void* render2d = reinterpret_cast<void*>(g_exeBase + kRvaRender2DObj);

    int physX1 = g_vpScaleX(vpStack, nullptr, static_cast<int>(x));
    int physX2 = g_vpScaleX(vpStack, nullptr, static_cast<int>(x) + static_cast<int>(w));
    int drawX  = physX1 + ((physX2 - physX1) - glyphCopy.physW) / 2;
    int drawY  = g_vpScaleY(vpStack, nullptr, static_cast<int>(y_line_top)) + glyphCopy.physOffsetY;

    int8_t pushed = g_vpPush(vpStack, nullptr, rawVp);
    g_render2DDrawSpr(
        render2d, nullptr,
        static_cast<uint16_t>(drawX),
        static_cast<uint16_t>(drawY),
        static_cast<int16_t>(drawX + glyphCopy.physW - 1),
        static_cast<int16_t>(drawY + glyphCopy.physH - 1),
        color,
        atlasTex,
        flag1,
        flag2,
        0, // flag3 = 0 (matches native FontRaster path)
        glyphCopy.srcX1,
        glyphCopy.srcY1,
        glyphCopy.srcX2,
        glyphCopy.srcY2,
        0,
        3,
        0.0f);
    if (pushed) {
        g_vpPop(vpStack, nullptr);
    }
}

// ============================================================================
// CJK-Aware Multi-Line Layout Hooks (Word Wrap + Zero-Width '_' + Kinsoku)
// ============================================================================
int16_t MeasureFontCharWidth(Font2D* self, uint16_t ch, int16_t spaceW, float scaleX) {
    if (ch == ' ') {
        return spaceW;
    }
    if (ch == '\t') {
        return static_cast<int16_t>(spaceW * 8);
    }
    FontInfo* fi = Hook_GetCharInfo(self, nullptr, ch);
    if (fi) {
        return EngineRound(static_cast<double>(fi->width) * static_cast<double>(scaleX));
    }
    return spaceW;
}

int16_t FASTCALL_CC Hook_TextWidth(
    Font2D* self, void* /*edx*/,
    const char* textPtr,
    int16_t maxChars,
    int16_t maxWidth,
    int16_t forceUpper,
    float scaleX) {
    if (maxWidth <= 0 || !self || !self->init_flag || !textPtr) {
        return g_origTextWidth(self, nullptr, textPtr, maxChars, maxWidth, forceUpper, scaleX);
    }

    const int16_t interSp = EngineRound(static_cast<double>(self->inter_char_sp) * static_cast<double>(scaleX));
    const int16_t spaceW  = EngineRound(static_cast<double>(self->space_width) * static_cast<double>(scaleX));

    std::vector<LayoutAtom> atoms;
    std::vector<LayoutLine> lines;
    LayoutTextLines(
        textPtr,
        static_cast<int>(maxChars),
        static_cast<int>(maxWidth),
        static_cast<int>(interSp),
        false,
        forceUpper == 1,
        [&](uint16_t ch) { return MeasureFontCharWidth(self, ch, spaceW, scaleX); },
        atoms,
        lines);

    int maxW = 0;
    for (const auto& line : lines) {
        if (line.width > maxW) {
            maxW = line.width;
        }
    }

    const int16_t lineCount = static_cast<int16_t>(std::max<size_t>(1, lines.size()));
    *reinterpret_cast<int16_t*>(g_exeBase + kRvaTextWidthLines) = lineCount;
    return static_cast<int16_t>(maxW);
}

int FASTCALL_CC Hook_PutParagraph(
    Font2D* self, void* /*edx*/,
    int16_t x1,
    int16_t y1,
    int16_t x2,
    int16_t y2,
    const char* textPtr,
    uint32_t color,
    int16_t lineSpace,
    int16_t startLine,
    int16_t dispFlag,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3,
    float scaleX,
    float scaleY,
    int8_t parseHighlight,
    int16_t maxDispChar) {
    if (!self || !self->init_flag || !textPtr) {
        return 0;
    }

    const int scaledFontH = EngineRound(static_cast<double>(self->font_height) * static_cast<double>(scaleY));
    if (static_cast<int>(y1) + scaledFontH - 1 > static_cast<int>(y2)) {
        return 0;
    }

    auto* pNextTextPtr = reinterpret_cast<const char**>(g_exeBase + kRvaParaNextTextPtr);
    auto* pNextTextY   = reinterpret_cast<int16_t*>(g_exeBase + kRvaParaNextTextY);
    auto* pLineCount   = reinterpret_cast<int16_t*>(g_exeBase + kRvaParaLineCount);
    auto* pFieldE8     = reinterpret_cast<int16_t*>(g_exeBase + kRvaParaFieldE8);
    *pLineCount = 0;
    *pFieldE8   = 0;

    if (dispFlag != 0) {
        const int screenW = *reinterpret_cast<int32_t*>(g_exeBase + kRvaScreenWidth);
        const int screenH = *reinterpret_cast<int32_t*>(g_exeBase + kRvaScreenHeight);
        if (x1 > x2 || y1 > y2 || x1 < 0 || y1 < 0 || x2 >= screenW || y2 >= screenH) {
            return 0;
        }
    }

    const int maxWidth = (x2 < 0) ? 0 : std::max<int>(1, static_cast<int>(x2) - static_cast<int>(x1) + 1);
    const int16_t interSp = EngineRound(static_cast<double>(self->inter_char_sp) * static_cast<double>(scaleX));
    const int16_t spaceW  = EngineRound(static_cast<double>(self->space_width) * static_cast<double>(scaleX));
    const int lineStep    = EngineRound(static_cast<double>(static_cast<int>(self->font_height) + static_cast<int>(lineSpace)) * static_cast<double>(scaleY));
    const uint32_t hlColor = *reinterpret_cast<uint32_t*>(g_exeBase + kRvaHighlightColor);

    std::vector<LayoutAtom> atoms;
    std::vector<LayoutLine> lines;
    const char* endPtr = LayoutTextLines(
        textPtr,
        -1,
        maxWidth,
        static_cast<int>(interSp),
        parseHighlight != 0,
        false,
        [&](uint16_t ch) { return MeasureFontCharWidth(self, ch, spaceW, scaleX); },
        atoms,
        lines);

    if (lines.empty()) {
        *pNextTextPtr = endPtr;
        *pNextTextY   = static_cast<int16_t>(static_cast<int>(y1) + lineStep);
        *pLineCount   = 1;
        return 1;
    }

    int curY = static_cast<int>(y1);
    int16_t drawnChars = 1;
    int16_t lineCount  = 0;
    const char* nextPtr = endPtr;
    const int skipBefore = static_cast<int>(startLine) - 1;

    for (size_t li = 0; li < lines.size(); ++li) {
        const LayoutLine& line = lines[li];
        if (static_cast<int>(lineCount) >= skipBefore) {
            if (curY + scaledFontH - 1 > static_cast<int>(y2)) {
                nextPtr = line.srcStart;
                break;
            }

            if (dispFlag != 0) {
                int curX = static_cast<int>(x1);
                for (size_t ai = line.atomStart; ai < line.atomEnd; ++ai) {
                    const LayoutAtom& a = atoms[ai];
                    if (a.ch == ' ') {
                        curX += spaceW;
                        if (x2 >= 0 && curX - 1 > static_cast<int>(x2)) break;
                        curX += interSp;
                        continue;
                    }
                    if (a.ch == '\t') {
                        curX += static_cast<int>(spaceW) * 8;
                        if (x2 >= 0 && curX - 1 > static_cast<int>(x2)) break;
                        curX += interSp;
                        continue;
                    }

                    FontInfo* fi = Hook_GetCharInfo(self, nullptr, a.ch);
                    if (fi) {
                        const int16_t w = EngineRound(static_cast<double>(fi->width) * static_cast<double>(scaleX));
                        const int16_t h = EngineRound(static_cast<double>(fi->height) * static_cast<double>(scaleY));
                        const int16_t yDraw = static_cast<int16_t>(
                            curY + EngineRound(static_cast<double>(fi->offset_y) * static_cast<double>(scaleY)));
                        if (x2 >= 0 && curX + static_cast<int>(w) - 1 > static_cast<int>(x2)) {
                            break;
                        }
                        if (w > 0) {
                            if (maxDispChar == -1 || drawnChars <= maxDispChar) {
                                const uint32_t drawColor = a.highlight ? hlColor : color;
                                Hook_PutChar(
                                    self, nullptr,
                                    a.ch,
                                    static_cast<int16_t>(curX),
                                    static_cast<int16_t>(curY),
                                    yDraw,
                                    w,
                                    h,
                                    fi,
                                    drawColor,
                                    flag1,
                                    flag2,
                                    flag3);
                            }
                            ++drawnChars;
                            curX += w;
                        }
                    }
                    curX += interSp;
                }
            }

            curY += lineStep;
        }
        ++lineCount;
    }

    // Guarantee forward progress for Font2D::count_line pagination loops
    if (nextPtr == textPtr && *textPtr != '\0' && static_cast<uint8_t>(*textPtr) != 0x1A) {
        DecodeGbkChar(textPtr, &nextPtr);
    }

    *pNextTextPtr = nextPtr;
    *pNextTextY   = static_cast<int16_t>(curY);
    *pLineCount   = (lineCount > 0) ? lineCount : 1;
    return 1;
}

void FASTCALL_CC Hook_PutParagraphAlign(
    Font2D* self, void* /*edx*/,
    int16_t x1,
    int16_t y1,
    int16_t x2,
    int16_t y2,
    const char* textPtr,
    uint32_t color,
    int16_t lineSpace,
    int16_t forceUpper,
    uint16_t flag1,
    uint16_t flag2,
    uint16_t flag3,
    float scaleX,
    float scaleY,
    int8_t align) {
    if (!self || !self->init_flag || !textPtr || !*textPtr) {
        return;
    }

    const int maxWidth    = (x2 >= x1) ? (static_cast<int>(x2) - static_cast<int>(x1) + 1) : 1;
    const int16_t interSp = EngineRound(static_cast<double>(self->inter_char_sp) * static_cast<double>(scaleX));
    const int16_t spaceW  = EngineRound(static_cast<double>(self->space_width) * static_cast<double>(scaleX));
    const int scaledFontH = EngineRound(static_cast<double>(self->font_height) * static_cast<double>(scaleY));
    const int scaledStdH  = EngineRound(static_cast<double>(self->std_font_height) * static_cast<double>(scaleY));
    const int lineStep    = EngineRound(static_cast<double>(static_cast<int>(self->font_height) + static_cast<int>(lineSpace)) * static_cast<double>(scaleY));

    std::vector<LayoutAtom> atoms;
    std::vector<LayoutLine> lines;
    LayoutTextLines(
        textPtr,
        -1,
        maxWidth,
        static_cast<int>(interSp),
        false,
        forceUpper == 1,
        [&](uint16_t ch) { return MeasureFontCharWidth(self, ch, spaceW, scaleX); },
        atoms,
        lines);

    if (lines.empty()) {
        return;
    }

    // Pass 0 equivalent: measure vertical extent for vertical centering inside [y1, y2]
    size_t fitCount = 1;
    int finalY = static_cast<int>(y1);
    while (fitCount < lines.size() && finalY + lineStep + scaledFontH <= static_cast<int>(y2)) {
        finalY += lineStep;
        ++fitCount;
    }

    int startY = static_cast<int>(y1) + ((static_cast<int>(y2) + 1) - finalY - scaledStdH) / 2;
    if (startY < static_cast<int>(y1)) {
        startY = static_cast<int>(y1);
    }

    // Pass 1 equivalent: render each line according to alignment (1=left, 2=center, 3=right)
    std::string lineStr;
    int curY = startY;
    for (size_t li = 0; li < fitCount; ++li) {
        if (li > 0 && curY + scaledFontH > static_cast<int>(y2)) {
            break;
        }
        const LayoutLine& line = lines[li];
        if (line.atomEnd > line.atomStart) {
            lineStr.clear();
            lineStr.reserve((line.atomEnd - line.atomStart) * 2);
            for (size_t ai = line.atomStart; ai < line.atomEnd; ++ai) {
                const uint16_t ch = atoms[ai].ch;
                if (ch > 0xFF) {
                    lineStr.push_back(static_cast<char>((ch >> 8) & 0xFF));
                    lineStr.push_back(static_cast<char>(ch & 0xFF));
                } else {
                    lineStr.push_back(static_cast<char>(ch & 0xFF));
                }
            }

            if (align == 2) {
                int drawX = static_cast<int>(x1) + (maxWidth - line.width) / 2;
                if (drawX < static_cast<int>(x1)) {
                    drawX = static_cast<int>(x1);
                }
                g_origPut(
                    self, nullptr,
                    static_cast<int16_t>(drawX),
                    static_cast<int16_t>(curY),
                    lineStr.c_str(),
                    color,
                    x2,
                    forceUpper,
                    flag1,
                    flag2,
                    flag3,
                    scaleX,
                    scaleY);
            } else if (align == 1) {
                g_origPut(
                    self, nullptr,
                    x1,
                    static_cast<int16_t>(curY),
                    lineStr.c_str(),
                    color,
                    x2,
                    forceUpper,
                    flag1,
                    flag2,
                    flag3,
                    scaleX,
                    scaleY);
            } else if (align == 3) {
                g_origPutRight(
                    self, nullptr,
                    x2,
                    static_cast<int16_t>(curY),
                    lineStr.c_str(),
                    color,
                    forceUpper,
                    flag1,
                    flag2,
                    flag3,
                    scaleX,
                    scaleY);
            }
        }
        curY += lineStep;
    }
}

// ============================================================================
// Safe 5-byte ILT Thunk Patcher
// ============================================================================
bool PatchIltThunk(uintptr_t iltRva, uintptr_t expectedTargetRva, void* hookFn, const char* name) {
    uint8_t* thunk = reinterpret_cast<uint8_t*>(g_exeBase + iltRva);
    if (thunk[0] != 0xE9) {
        Log("[Hook] SKIP %s: byte at ILT RVA 0x%X is 0x%02X (expected 0xE9)",
            name, static_cast<unsigned>(iltRva), thunk[0]);
        return false;
    }

    int32_t oldRel = *reinterpret_cast<int32_t*>(thunk + 1);
    uintptr_t actualTarget = reinterpret_cast<uintptr_t>(thunk) + 5 + static_cast<intptr_t>(oldRel);
    uintptr_t expectedTarget = g_exeBase + expectedTargetRva;
    if (actualTarget != expectedTarget) {
        Log("[Hook] SKIP %s: ILT target mismatch (actual=0x%p expected=0x%p)",
            name, reinterpret_cast<void*>(actualTarget), reinterpret_cast<void*>(expectedTarget));
        return false;
    }

    DWORD oldProt = 0;
    if (!VirtualProtect(thunk, 5, PAGE_EXECUTE_READWRITE, &oldProt)) {
        Log("[Hook] FAIL %s: VirtualProtect error %lu", name, GetLastError());
        return false;
    }

    intptr_t newRel = reinterpret_cast<intptr_t>(hookFn) - (reinterpret_cast<intptr_t>(thunk) + 5);
    *reinterpret_cast<int32_t*>(thunk + 1) = static_cast<int32_t>(newRel);

    DWORD dummy = 0;
    VirtualProtect(thunk, 5, oldProt, &dummy);
    FlushInstructionCache(GetCurrentProcess(), thunk, 5);
    Log("[Hook] Installed %s at ILT 0x%p -> %p (orig 0x%p)",
        name, thunk, hookFn, reinterpret_cast<void*>(expectedTarget));
    return true;
}

bool PatchRdataString(uintptr_t rva, const char* expectedAscii, const char* gbkReplacement, const char* label) {
    const size_t expLen = std::strlen(expectedAscii);
    const size_t repLen = std::strlen(gbkReplacement);
    if (repLen > expLen) {
        Log("[Patch] SKIP %s: replacement (%zu) exceeds slot (%zu)", label, repLen, expLen);
        return false;
    }
    char* dst = reinterpret_cast<char*>(g_exeBase + rva);
    if (std::memcmp(dst, expectedAscii, expLen + 1) != 0) {
        Log("[Patch] SKIP %s: signature mismatch at RVA 0x%X", label, static_cast<unsigned>(rva));
        return false;
    }
    DWORD oldProt = 0;
    if (!VirtualProtect(dst, expLen + 1, PAGE_READWRITE, &oldProt)) {
        Log("[Patch] FAIL %s: VirtualProtect error %lu", label, GetLastError());
        return false;
    }
    std::memcpy(dst, gbkReplacement, repLen + 1);
    if (repLen < expLen) {
        std::memset(dst + repLen + 1, 0, expLen - repLen);
    }
    DWORD dummy = 0;
    VirtualProtect(dst, expLen + 1, oldProt, &dummy);
    Log("[Patch] Localized hardcoded string '%s' at 0x%p", label, dst);
    return true;
}

bool VerifyExeVersion() {
    auto* dos = reinterpret_cast<IMAGE_DOS_HEADER*>(g_exeBase);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return false;
    auto* nt = reinterpret_cast<IMAGE_NT_HEADERS*>(g_exeBase + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return false;
    uint32_t ts = nt->FileHeader.TimeDateStamp;
    Log("[Init] re2.exe base=0x%p TimeDateStamp=%u (expected=%u)",
        reinterpret_cast<void*>(g_exeBase), ts, kExpectedTimeDateStamp);
    if (ts != kExpectedTimeDateStamp) {
        Log("[Init] WARNING: PE timestamp differs; verifying ILT signatures before hooking.");
    }
    return true;
}

} // namespace

void InitializeHooks() {
    InitializeCriticalSection(&g_lock);
    g_lockInit = true;

    LoadConfig();
    g_exeBase = reinterpret_cast<uintptr_t>(GetModuleHandleA(nullptr));
    Log("=== RE2 zh-CN PoC Hook Init ===");

    if (!VerifyExeVersion()) {
        Log("[Init] Invalid PE header, aborting hooks.");
        return;
    }

    g_origGetCharInfo  = reinterpret_cast<FnGetCharInfo>(g_exeBase + kRvaOrigGetCharInfo);
    g_origPutChar      = reinterpret_cast<FnPutChar>(g_exeBase + kRvaOrigPutChar);
    g_origTextWidth    = reinterpret_cast<FnTextWidth>(g_exeBase + kRvaOrigTextWidth);
    g_origPut          = reinterpret_cast<FnPut>(g_exeBase + kRvaOrigPut);
    g_origPutRight     = reinterpret_cast<FnPutRight>(g_exeBase + kRvaOrigPutRight);
    g_origPutPara      = reinterpret_cast<FnPutParagraph>(g_exeBase + kRvaOrigPutParagraph);
    g_origPutParaAlign = reinterpret_cast<FnPutParagraphAlign>(g_exeBase + kRvaOrigPutParaAlign);
    g_texMgrAlloc      = reinterpret_cast<FnTexMgrAlloc>(g_exeBase + kRvaTexMgrAlloc);
    g_texMgrFree       = reinterpret_cast<FnTexMgrFree>(g_exeBase + kRvaTexMgrFree);
    g_tex2DCreate      = reinterpret_cast<FnTex2DCreate>(g_exeBase + kRvaTex2DCreate);
    g_render2DDrawSpr  = reinterpret_cast<FnRender2DDrawSprite>(g_exeBase + kRvaRender2DDrawSpr);
    g_vpScaleX         = reinterpret_cast<FnVpScale>(g_exeBase + kRvaVpScaleX);
    g_vpScaleY         = reinterpret_cast<FnVpScale>(g_exeBase + kRvaVpScaleY);
    g_vpPush           = reinterpret_cast<FnVpPush>(g_exeBase + kRvaVpPush);
    g_vpPop            = reinterpret_cast<FnVpPop>(g_exeBase + kRvaVpPop);

    PatchIltThunk(kRvaIltGetCharInfo, kRvaOrigGetCharInfo, reinterpret_cast<void*>(&Hook_GetCharInfo), "Font2D::get_char_info");
    PatchIltThunk(kRvaIltPutChar,     kRvaOrigPutChar,     reinterpret_cast<void*>(&Hook_PutChar),     "Font2D::put_char");
    PatchIltThunk(kRvaIltToUpperC3,   0x0049EB20,          reinterpret_cast<void*>(&Hook_ToUpperCase3),"CodePageC3::toupper");
    PatchIltThunk(kRvaIltToLowerC3,   0x0049EB10,          reinterpret_cast<void*>(&Hook_ToLowerCase3),"CodePageC3::tolower");

    if (g_cfg.cjkWordWrap) {
        PatchIltThunk(kRvaIltTextWidth,    kRvaOrigTextWidth,    reinterpret_cast<void*>(&Hook_TextWidth),         "Font2D::text_width");
        PatchIltThunk(kRvaIltPutParagraph, kRvaOrigPutParagraph, reinterpret_cast<void*>(&Hook_PutParagraph),      "Font2D::put_paragraph");
        PatchIltThunk(kRvaIltPutParaAlign, kRvaOrigPutParaAlign, reinterpret_cast<void*>(&Hook_PutParagraphAlign), "Font2D::put_paragraph_align");
    } else {
        Log("[Hook] CjkWordWrap=0; using native engine paragraph layout.");
    }

    // Disable CP850->Windows-1252 byte mangling on STD.SET DBF strings (0x8B7AF0 skips entries == '?')
    uint8_t* oemHi = reinterpret_cast<uint8_t*>(g_exeBase + kRvaOemToAnsiHiTbl);
    if (oemHi[0] == 0xC7 && oemHi[1] == 0xFC && oemHi[2] == 0xE9 && oemHi[3] == 0xE2) {
        DWORD oldProt = 0;
        if (VirtualProtect(oemHi, 128, PAGE_READWRITE, &oldProt)) {
            std::memset(oemHi, 0x3F, 128);
            DWORD dummy = 0;
            VirtualProtect(oemHi, 128, oldProt, &dummy);
            Log("[Patch] Disabled CP850->Win1252 DBF byte table at 0x%p", oemHi);
        }
    } else {
        Log("[Patch] SKIP CP850->Win1252 table: unexpected signature %02X %02X %02X %02X",
            oemHi[0], oemHi[1], oemHi[2], oemHi[3]);
    }

    // Localize hardcoded option labels (matching help.res OpEdgePn / OpFrmLim)
    PatchRdataString(kRvaStrEdgePanning, "EDGE PANNING", "\xB1\xDF\xD4\xB5\xB9\xF6\xC6\xC1", "EDGE PANNING");
    PatchRdataString(kRvaStrFrameLimit,  "Frame Limit",  "\xD6\xA1\xC2\xCA\xC9\xCF\xCF\xDE", "Frame Limit");
}

void ShutdownHooks() {
    if (g_lockInit) {
        EnterCriticalSection(&g_lock);
        g_atlas.Shutdown();
        LeaveCriticalSection(&g_lock);
        DeleteCriticalSection(&g_lock);
        g_lockInit = false;
    }
    if (g_logFile) {
        Log("=== RE2 zh-CN PoC Hook Shutdown ===");
        fclose(g_logFile);
        g_logFile = nullptr;
    }
}

} // namespace re2zh

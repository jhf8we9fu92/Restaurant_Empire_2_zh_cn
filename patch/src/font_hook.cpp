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
#include <iterator>
#include <string>
#include <unordered_map>
#include <vector>

#include "cjk_layout.h"
#include "engine_signatures.h"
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

// Only the prefix is shared. The raster settings and metrics moved independently.
struct Font2D {
    uint8_t init_flag;
    char name[37];
    void* texture;
    char firstFaceByte;
};
static_assert(offsetof(Font2D, firstFaceByte) == 0x2A);

struct RasterSettings {
    int16_t size, style;
};

struct FontMetrics {
    int16_t max_char_height, std_font_height, font_height, space_width, inter_char_sp;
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

GlyphAddresses g_glyphs;
ParagraphAddresses g_paragraphs;

template <class T>
T ReadFontFields(const Font2D* font, size_t legacyOffset, size_t offset150) {
    const size_t offset = g_glyphs.layout == FontLayout::V150 ? offset150 : legacyOffset;
    T fields;
    std::memcpy(&fields, reinterpret_cast<const uint8_t*>(font) + offset, sizeof(fields));
    return fields;
}

FontMetrics Metrics(const Font2D* font) {
    return ReadFontFields<FontMetrics>(font, 0x5C, 0xE6);
}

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
// Viewport scale, matching the engine's Font2D raster path.
// ============================================================================
float GetCurrentViewportScale() {
    int count;
    std::memcpy(&count, reinterpret_cast<const void*>(g_glyphs.viewportCount), sizeof(count));
    const Address vpAddr = count > 0 && count <= 8
        ? g_glyphs.viewportArray + static_cast<size_t>(count - 1) * g_glyphs.viewportStride
        : g_glyphs.baseViewport;
    float s;
    std::memcpy(&s, reinterpret_cast<const void*>(vpAddr), sizeof(s));
    if (!(s > 0.1f && s <= 8.0f)) {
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

    const auto raster = ReadFontFields<RasterSettings>(font, 0x4A, 0x92);
    int px = raster.size;
    if (px <= 0) {
        // Non-Verdana bitmap fonts (e.g., font_futura_14_bold, CC_large_font)
        const auto metrics = Metrics(font);
        if (metrics.font_height > 0) {
            px = static_cast<int>(std::lround(metrics.font_height * 0.85f));
        } else if (metrics.max_char_height > 0) {
            px = static_cast<int>(std::lround(metrics.max_char_height * 0.85f));
        } else {
            px = 12;
        }
    }
    px = static_cast<int>(std::lround(px * g_cfg.sizeScale));
    if (px < g_cfg.minLogicalPx) px = g_cfg.minLogicalPx;
    if (px > 48) px = 48;
    spec.logicalPx = px;

    int style = 0;
    if (font->firstFaceByte ||
        (g_glyphs.layout == FontLayout::V150 && ReadFontFields<char>(font, 0x2A, 0x6A))) {
        style = raster.style & 7;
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
        void* curDev = *reinterpret_cast<void**>(g_glyphs.d3dDevice);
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
        void* texMgr = reinterpret_cast<void*>(g_glyphs.textureManager);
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

        // Composite ARGB pixels using the engine's FontRaster formula.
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
        const int lineHeight = font ? Metrics(font).font_height : 0;
        int linePhysH = static_cast<int>(std::lround((lineHeight > 0 ? lineHeight : spec.logicalPx) * scale));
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

// Limit the engine's Case-3 ASCII conversion to the corresponding letter range.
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

    // Draw at 1:1 physical resolution, matching the native raster path.
    void* vpStack  = reinterpret_cast<void*>(g_glyphs.viewport);
    void* rawVp    = reinterpret_cast<void*>(g_glyphs.rawViewport);
    void* render2d = reinterpret_cast<void*>(g_glyphs.render2d);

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

    const auto metrics = Metrics(self);
    const int16_t interSp = EngineRound(static_cast<double>(metrics.inter_char_sp) * static_cast<double>(scaleX));
    const int16_t spaceW  = EngineRound(static_cast<double>(metrics.space_width) * static_cast<double>(scaleX));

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
    *reinterpret_cast<int16_t*>(g_paragraphs.textWidthLines) = lineCount;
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

    const auto metrics = Metrics(self);
    const int scaledFontH = EngineRound(static_cast<double>(metrics.font_height) * static_cast<double>(scaleY));
    if (static_cast<int>(y1) + scaledFontH - 1 > static_cast<int>(y2)) {
        return 0;
    }

    auto* pNextTextPtr = reinterpret_cast<const char**>(g_paragraphs.nextText);
    auto* pNextTextY   = reinterpret_cast<int16_t*>(g_paragraphs.nextY);
    auto* pLineCount   = reinterpret_cast<int16_t*>(g_paragraphs.lineCount);
    auto* pParagraphField = reinterpret_cast<int16_t*>(g_paragraphs.paragraphField);
    *pLineCount = 0;
    *pParagraphField = 0;

    if (dispFlag != 0) {
        const int screenW = *reinterpret_cast<int32_t*>(g_paragraphs.screenWidth);
        const int screenH = *reinterpret_cast<int32_t*>(g_paragraphs.screenHeight);
        if (x1 > x2 || y1 > y2 || x1 < 0 || y1 < 0 || x2 >= screenW || y2 >= screenH) {
            return 0;
        }
    }

    const int maxWidth = (x2 < 0) ? 0 : std::max<int>(1, static_cast<int>(x2) - static_cast<int>(x1) + 1);
    const int16_t interSp = EngineRound(static_cast<double>(metrics.inter_char_sp) * static_cast<double>(scaleX));
    const int16_t spaceW  = EngineRound(static_cast<double>(metrics.space_width) * static_cast<double>(scaleX));
    const int lineStep    = EngineRound(static_cast<double>(static_cast<int>(metrics.font_height) + static_cast<int>(lineSpace)) * static_cast<double>(scaleY));
    const uint32_t hlColor = *reinterpret_cast<const uint32_t*>(g_paragraphs.highlightColor);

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
    const auto metrics = Metrics(self);
    const int16_t interSp = EngineRound(static_cast<double>(metrics.inter_char_sp) * static_cast<double>(scaleX));
    const int16_t spaceW  = EngineRound(static_cast<double>(metrics.space_width) * static_cast<double>(scaleX));
    const int scaledFontH = EngineRound(static_cast<double>(metrics.font_height) * static_cast<double>(scaleY));
    const int scaledStdH  = EngineRound(static_cast<double>(metrics.std_font_height) * static_cast<double>(scaleY));
    const int lineStep    = EngineRound(static_cast<double>(static_cast<int>(metrics.font_height) + static_cast<int>(lineSpace)) * static_cast<double>(scaleY));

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
// Commit a feature's operand edits only after validating and preparing the whole group.
// ============================================================================
struct CodeEdit {
    Address operand;
    Address expected;
    Address replacement;
    const char* name;
    DWORD protection{};
};

CodeEdit Redirect(const EngineBranch& branch, void* hook, const char* name) {
    if (!branch.site || *reinterpret_cast<const uint8_t*>(branch.site) != 0xE9) {
        return {0, 0, 0, name};
    }
    const Address nextInstruction = branch.site + 5;
    return {branch.site + 1, branch.target - nextInstruction,
            reinterpret_cast<Address>(hook) - nextInstruction, name};
}

bool ApplyCodeEdits(CodeEdit* edits, size_t count) {
    for (size_t i = 0; i < count; ++i) {
        const auto& edit = edits[i];
        if (!edit.operand || std::memcmp(reinterpret_cast<const void*>(edit.operand),
                                         &edit.expected, sizeof(edit.expected)) != 0) {
            Log("[Hook] SKIP %s: operand mismatch", edit.name);
            return false;
        }
        for (size_t j = 0; j < i; ++j) {
            if (edit.operand < edits[j].operand + sizeof(Address) &&
                edits[j].operand < edit.operand + sizeof(Address)) {
                Log("[Hook] SKIP %s: overlapping edits", edit.name);
                return false;
            }
        }
    }

    size_t prepared = 0;
    while (prepared < count) {
        auto& edit = edits[prepared];
        if (!VirtualProtect(reinterpret_cast<void*>(edit.operand), sizeof(Address),
                            PAGE_EXECUTE_READWRITE, &edit.protection)) {
            Log("[Hook] FAIL %s: VirtualProtect error %lu", edit.name, GetLastError());
            break;
        }
        ++prepared;
    }
    const bool ready = prepared == count;
    if (ready) {
        for (size_t i = 0; i < count; ++i) {
            const auto& edit = edits[i];
            auto* operand = reinterpret_cast<void*>(edit.operand);
            std::memcpy(operand, &edit.replacement, sizeof(edit.replacement));
            FlushInstructionCache(GetCurrentProcess(), operand, sizeof(Address));
        }
    }
    // Several operands can share the same code page.
    while (prepared > 0) {
        const auto& edit = edits[--prepared];
        DWORD unused;
        if (!VirtualProtect(reinterpret_cast<void*>(edit.operand), sizeof(Address),
                            edit.protection, &unused)) {
            Log("[Hook] FAIL %s: restoring page protection failed (%lu)", edit.name, GetLastError());
        }
    }
    if (ready) {
        for (size_t i = 0; i < count; ++i) {
            Log("[Hook] Installed %s at %p", edits[i].name, reinterpret_cast<void*>(edits[i].operand));
        }
    }
    return ready;
}

bool PatchRdataString(Address address, const char* expectedAscii, const char* gbkReplacement) {
    if (!address) return false;
    const char* label = expectedAscii;
    const size_t expLen = std::strlen(expectedAscii);
    const size_t repLen = std::strlen(gbkReplacement);
    if (repLen > expLen) {
        Log("[Patch] SKIP %s: replacement (%zu) exceeds slot (%zu)", label, repLen, expLen);
        return false;
    }
    char* dst = reinterpret_cast<char*>(address);
    if (std::memcmp(dst, expectedAscii, expLen + 1) != 0) {
        Log("[Patch] SKIP %s: signature mismatch at %p", label, dst);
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

} // namespace

void InitializeHooks() {
    InitializeCriticalSection(&g_lock);
    g_lockInit = true;

    LoadConfig();
    Log("=== RE2 zh-CN Hook Init ===");
    EngineImage image;
    if (!image.Open(reinterpret_cast<Address>(GetModuleHandleW(nullptr)), Log)) {
        Log("[Init] Unsupported or unreadable x86 PE image, skipping patches.");
        return;
    }
    // Resolve while all ILT entries still point to their engine functions.
    const bool glyphsResolved = image.ResolveGlyphs(g_glyphs);
    const bool paragraphsResolved = glyphsResolved && g_cfg.cjkWordWrap &&
                                    image.ResolveParagraphs(g_glyphs, g_paragraphs);
    EngineBranch lower, upper;
    const bool caseResolved = image.ResolveCaseConversion(lower, upper);
    const auto dbfTable = image.FindDbfTable();
    const auto labels = image.ResolveOptionLabels();

    bool glyphsInstalled = false;
    if (glyphsResolved) {
        g_origGetCharInfo = reinterpret_cast<FnGetCharInfo>(g_glyphs.getCharInfo.target);
        g_origPutChar = reinterpret_cast<FnPutChar>(g_glyphs.putChar.target);
        g_texMgrAlloc = reinterpret_cast<FnTexMgrAlloc>(g_glyphs.textureAlloc);
        g_texMgrFree = reinterpret_cast<FnTexMgrFree>(g_glyphs.textureFree);
        g_tex2DCreate = reinterpret_cast<FnTex2DCreate>(g_glyphs.textureCreate);
        g_render2DDrawSpr = reinterpret_cast<FnRender2DDrawSprite>(g_glyphs.drawSprite);
        g_vpScaleX = reinterpret_cast<FnVpScale>(g_glyphs.scaleX);
        g_vpScaleY = reinterpret_cast<FnVpScale>(g_glyphs.scaleY);
        g_vpPush = reinterpret_cast<FnVpPush>(g_glyphs.pushViewport);
        g_vpPop = reinterpret_cast<FnVpPop>(g_glyphs.popViewport);
        CodeEdit edits[] = {
            Redirect(g_glyphs.getCharInfo, reinterpret_cast<void*>(&Hook_GetCharInfo), "Font2D::get_char_info"),
            Redirect(g_glyphs.putChar, reinterpret_cast<void*>(&Hook_PutChar), "Font2D::put_char"),
        };
        glyphsInstalled = ApplyCodeEdits(edits, std::size(edits));
    }
    if (!glyphsInstalled) Log("[Hook] SKIP glyph rendering group");

    if (caseResolved) {
        CodeEdit edits[] = {
            Redirect(lower, reinterpret_cast<void*>(&Hook_ToLowerCase3), "CodePageC3::tolower"),
            Redirect(upper, reinterpret_cast<void*>(&Hook_ToUpperCase3), "CodePageC3::toupper"),
        };
        ApplyCodeEdits(edits, std::size(edits));
    }

    if (!g_cfg.cjkWordWrap) {
        Log("[Hook] CjkWordWrap=0; using native engine paragraph layout.");
    } else if (glyphsInstalled && paragraphsResolved) {
        g_origTextWidth = reinterpret_cast<FnTextWidth>(g_paragraphs.textWidth.target);
        g_origPut = reinterpret_cast<FnPut>(g_paragraphs.put);
        g_origPutRight = reinterpret_cast<FnPutRight>(g_paragraphs.putRight);
        g_origPutPara = reinterpret_cast<FnPutParagraph>(g_paragraphs.putParagraph.target);
        g_origPutParaAlign = reinterpret_cast<FnPutParagraphAlign>(g_paragraphs.putParagraphAlign.target);
        CodeEdit edits[] = {
            Redirect(g_paragraphs.textWidth, reinterpret_cast<void*>(&Hook_TextWidth), "Font2D::text_width"),
            Redirect(g_paragraphs.putParagraph, reinterpret_cast<void*>(&Hook_PutParagraph), "Font2D::put_paragraph"),
            Redirect(g_paragraphs.putParagraphAlign, reinterpret_cast<void*>(&Hook_PutParagraphAlign),
                     "Font2D::put_paragraph_align"),
        };
        ApplyCodeEdits(edits, std::size(edits));
    } else {
        Log("[Hook] SKIP CJK paragraph layout group");
    }

    // The validated DBF conversion skips entries with the value 0x3F.
    if (dbfTable) {
        auto* oemHi = reinterpret_cast<void*>(dbfTable);
        DWORD oldProt = 0;
        if (VirtualProtect(oemHi, 128, PAGE_READWRITE, &oldProt)) {
            std::memset(oemHi, 0x3F, 128);
            DWORD dummy = 0;
            VirtualProtect(oemHi, 128, oldProt, &dummy);
            Log("[Patch] Disabled CP850->Win1252 DBF byte table at 0x%p", oemHi);
        } else {
            Log("[Patch] FAIL DBF byte table: VirtualProtect error %lu", GetLastError());
        }
    }

    // Localize hardcoded option labels.
    PatchRdataString(labels.edgePanning, "EDGE PANNING", "\xB1\xDF\xD4\xB5\xB9\xF6\xC6\xC1");
    PatchRdataString(labels.frameLimit, "Frame Limit", "\xD6\xA1\xC2\xCA\xC9\xCF\xCF\xDE");
    PatchRdataString(labels.zoomSpeed, "ZOOM SPEED", "\xCB\xF5\xB7\xC5\xCB\xD9\xB6\xC8");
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
        Log("=== RE2 zh-CN Hook Shutdown ===");
        fclose(g_logFile);
        g_logFile = nullptr;
    }
}

} // namespace re2zh

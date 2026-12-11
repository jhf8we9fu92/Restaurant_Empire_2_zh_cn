#pragma once

#include <cstddef>
#include <cstdint>
#include <string_view>

namespace re2zh {

using Address = uintptr_t;

struct EngineBranch {
    Address site{};
    Address target{};
};

struct GlyphAddresses {
    EngineBranch getCharInfo, putChar;
    Address textureManager{}, textureAlloc{}, textureFree{}, textureCreate{}, d3dDevice{};
    Address render2d{}, drawSprite{};
    Address viewport{}, baseViewport{}, rawViewport{}, viewportCount{}, viewportArray{};
    Address scaleX{}, scaleY{}, pushViewport{}, popViewport{};
};

struct ParagraphAddresses {
    EngineBranch textWidth, putParagraph, putParagraphAlign;
    Address put{}, putRight{}, highlightColor{}, screenWidth{}, screenHeight{};
    Address textWidthLines{}, nextText{}, nextY{}, lineCount{}, paragraphField{};
};

class EngineImage {
public:
    using Logger = void (*)(const char*, ...);

    bool Open(Address base, Logger log);
    bool ResolveGlyphs(GlyphAddresses& out) const;
    bool ResolveCaseConversion(EngineBranch& lower, EngineBranch& upper) const;
    bool ResolveParagraphs(const GlyphAddresses& glyphs, ParagraphAddresses& out) const;
    Address FindDbfTable() const;
    Address FindOptionLabel(bool frameLimit) const;

private:
    struct Range {
        Address begin{};
        Address end{};
        bool Contains(Address at, size_t size = 1) const;
    };

    Address Find(Range range, std::string_view pattern, const char* name) const;
    Address FindCode(std::string_view pattern, const char* name) const;
    Address FindInFunction(Address function, std::string_view pattern, const char* name) const;
    EngineBranch FindThunk(Address target, const char* name) const;
    Address FollowCall(Address call) const;
    bool IsThunk(Address address) const;
    Address ReadDataAddress(Address operand, size_t size) const;
    bool Check(bool passed, const char* name) const;

    Logger log_{};
    Range code_, constants_, data_, ilt_;
};

} // namespace re2zh

#pragma once

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <vector>

namespace re2zh {

// Mirrors re2.exe rounding helper at 0x008A1E40 (round half away from zero).
inline int16_t EngineRound(double v) {
    if (v >= 0.0) {
        return static_cast<int16_t>(std::floor(v + 0.5));
    }
    return static_cast<int16_t>(-static_cast<int>(std::floor(-v + 0.5)));
}

inline bool IsGbkLead(uint8_t b) {
    return b >= 0x81u && b <= 0xFEu;
}

inline uint16_t AsciiToUpper(uint16_t ch) {
    if (ch >= 'a' && ch <= 'z') {
        return static_cast<uint16_t>(ch - 0x20);
    }
    return ch;
}

inline bool IsAsciiDigit(uint16_t ch) {
    return ch >= '0' && ch <= '9';
}

// ASCII characters that stay glued together inside Latin words / numbers / tokens.
inline bool IsAsciiWordChar(uint16_t ch) {
    if (ch > 0xFF) return false;
    return (ch >= 'A' && ch <= 'Z') ||
           (ch >= 'a' && ch <= 'z') ||
           (ch >= '0' && ch <= '9') ||
           ch == '-' || ch == '\'' || ch == '_' ||
           ch == '+' || ch == '#';
}

// Line-Start Forbidden (避头标点): must NOT appear at the start of a wrapped line.
// Includes paired —— (0xA1AA) and …… (0xA1AD) so they are neither split nor placed at line start.
inline bool IsNoLineStart(uint16_t ch) {
    if (ch <= 0xFF) {
        switch (ch) {
            case ',': case '.': case '!': case '?':
            case ':': case ';': case ')': case ']':
            case '}': case '%': case '/':
                return true;
            default:
                return false;
        }
    }
    switch (ch) {
        case 0xA3AC: // ， (U+FF0C)
        case 0xA1A3: // 。 (U+3002)
        case 0xA1A2: // 、 (U+3001)
        case 0xA3BA: // ： (U+FF1A)
        case 0xA3BB: // ； (U+FF1B)
        case 0xA3A1: // ！ (U+FF01)
        case 0xA3BF: // ？ (U+FF1F)
        case 0xA1B1: // ” (U+201D)
        case 0xA1AF: // ’ (U+2019)
        case 0xA3A9: // ） (U+FF09)
        case 0xA1B7: // 》 (U+300B)
        case 0xA1B5: // 〉 (U+3009)
        case 0xA1BF: // 】 (U+3011)
        case 0xA1BB: // 』 (U+300F)
        case 0xA1B9: // 」 (U+300D)
        case 0xA1B3: // 〕 (U+3015)
        case 0xA3DD: // ］ (U+FF3D)
        case 0xA3FD: // ｝ (U+FF5D)
        case 0xA1A4: // · (U+00B7)
        case 0xA1AB: // ～ (U+FF5E)
        case 0xA1AD: // … (U+2026) — prevents both splitting …… and line-start ……
        case 0xA1AA: // — (U+2014) — prevents both splitting —— and line-start ——
        case 0xA3A5: // ％ (U+FF05)
        case 0xA1E6: // ℃ (U+2103)
            return true;
        default:
            return false;
    }
}

// Line-End Forbidden (避尾标点): opening quotes/brackets/currency signs must NOT dangle at line end.
inline bool IsNoLineEnd(uint16_t ch) {
    if (ch <= 0xFF) {
        switch (ch) {
            case '(': case '[': case '{': case '$':
                return true;
            default:
                return false;
        }
    }
    switch (ch) {
        case 0xA1B0: // “ (U+201C)
        case 0xA1AE: // ‘ (U+2018)
        case 0xA3A8: // （ (U+FF08)
        case 0xA1B6: // 《 (U+300A)
        case 0xA1B4: // 〈 (U+3008)
        case 0xA1BE: // 【 (U+3010)
        case 0xA1BA: // 『 (U+300E)
        case 0xA1B8: // 「 (U+300C)
        case 0xA1B2: // 〔 (U+3014)
        case 0xA3DB: // ［ (U+FF3B)
        case 0xA3FB: // ｛ (U+FF5B)
        case 0xA3A4: // ￥ (U+FFE5)
            return true;
        default:
            return false;
    }
}

struct LayoutAtom {
    const char* srcPtr;     // start byte in original string (includes preceding '_' if highlight toggled)
    const char* srcEnd;     // byte immediately past this character in original string
    uint16_t    ch;         // 8-bit ASCII or 16-bit GBK code (uppercased if forceUpper)
    int16_t     width;      // scaled logical width
    bool        highlight;  // true if inside _..._
};

struct LayoutLine {
    size_t      atomStart;  // first atom index on this line
    size_t      atomEnd;    // one past last atom to draw (trailing wrap spaces trimmed)
    const char* srcStart;   // byte pointer into original string for this line's start
    const char* srcEnd;     // byte pointer into original string right after drawn atoms
    int         width;      // total rendered pixel width of [atomStart, atomEnd)
    bool        hardBreak;  // true if ended by '\n' or end-of-string (not auto-wrap)
};

// Decodes one GBK/ASCII character, stopping at '\0' or 0x1A.
inline uint16_t DecodeGbkChar(const char* p, const char** nextOut) {
    uint8_t b0 = static_cast<uint8_t>(*p);
    if (b0 == 0 || b0 == 0x1A) {
        if (nextOut) *nextOut = p;
        return b0;
    }
    if (IsGbkLead(b0)) {
        uint8_t b1 = static_cast<uint8_t>(p[1]);
        if (b1 != 0 && b1 != 0x1A) {
            if (nextOut) *nextOut = p + 2;
            return static_cast<uint16_t>((static_cast<uint16_t>(b0) << 8) | b1);
        }
    }
    if (nextOut) *nextOut = p + 1;
    return b0;
}

// Determines whether breaking immediately before atoms[i] (i > lineStart) is typographically legal.
inline bool CanBreakBefore(const std::vector<LayoutAtom>& atoms, size_t lineStart, size_t i) {
    if (i <= lineStart || i >= atoms.size()) {
        return true;
    }
    const uint16_t prev = atoms[i - 1].ch;
    const uint16_t cur  = atoms[i].ch;

    // 1. Line-end forbidden (e.g., “ ‘ （ 《 【 ( [ { $): never dangle at line end.
    if (IsNoLineEnd(prev)) {
        return false;
    }

    // 2. Space/tab allows breaking right before it, unless the next non-space char is line-start forbidden.
    if (cur == ' ' || cur == '\t') {
        size_t k = i + 1;
        while (k < atoms.size() && (atoms[k].ch == ' ' || atoms[k].ch == '\t')) {
            ++k;
        }
        if (k < atoms.size() && IsNoLineStart(atoms[k].ch)) {
            return false;
        }
        return true;
    }

    // 3. Line-start forbidden (includes both halves of —— and ……).
    if (IsNoLineStart(cur)) {
        return false;
    }

    // 4. Keep ASCII words, numbers, decimals (12.50), times (18:30), ratios (3/4), and thousands (1,000) intact.
    if (prev <= 0xFF && cur <= 0xFF) {
        if (prev == ' ' || prev == '\t') {
            return true;
        }
        if ((prev == '.' || prev == ':' || prev == ',' || prev == '/') &&
            IsAsciiDigit(cur) && i >= lineStart + 2 && IsAsciiDigit(atoms[i - 2].ch)) {
            return false;
        }
        if (IsAsciiWordChar(prev) && IsAsciiWordChar(cur)) {
            return false;
        }
    }

    return true;
}

inline int MeasureAtomSpanWidth(const std::vector<LayoutAtom>& atoms, size_t s, size_t e, int interSp) {
    if (e <= s) return 0;
    int total = 0;
    for (size_t i = s; i < e; ++i) {
        if (i > s) total += interSp;
        total += atoms[i].width;
    }
    return total;
}

// Lays out a GBK string into wrapped lines using CJK + Latin word breaking and push-down kinsoku.
//   measureChar(uint16_t ch) -> int16_t scaled logical width
//   maxChars < 0 means full string; >= 0 limits decoded characters (matches Font2D::text_width).
template <typename MeasureFn>
inline const char* LayoutTextLines(
    const char* textPtr,
    int maxChars,
    int maxWidth,
    int interSp,
    bool parseHighlight,
    bool forceUpper,
    MeasureFn&& measureChar,
    std::vector<LayoutAtom>& outAtoms,
    std::vector<LayoutLine>& outLines) {
    outAtoms.clear();
    outLines.clear();
    if (!textPtr) return nullptr;

    const char* p = textPtr;
    int charsRead = 0;
    bool inHighlight = false;
    const char* pendingHlPtr = nullptr;

    auto flushParagraph = [&](size_t paraAtomStart, const char* paraSrcStart, bool endedByNewline) {
        const size_t paraAtomEnd = outAtoms.size();
        if (paraAtomStart == paraAtomEnd) {
            if (endedByNewline) {
                LayoutLine empty{};
                empty.atomStart = paraAtomStart;
                empty.atomEnd   = paraAtomStart;
                empty.srcStart  = paraSrcStart;
                empty.srcEnd    = paraSrcStart;
                empty.width     = 0;
                empty.hardBreak = true;
                outLines.push_back(empty);
            }
            return;
        }

        size_t pos = paraAtomStart;
        while (pos < paraAtomEnd) {
            size_t fitEnd = pos;
            int curW = 0;

            if (maxWidth > 0) {
                while (fitEnd < paraAtomEnd) {
                    const int step = (fitEnd > pos ? interSp : 0) + outAtoms[fitEnd].width;
                    if (curW + step > maxWidth) {
                        break;
                    }
                    curW += step;
                    ++fitEnd;
                }
            } else {
                fitEnd = paraAtomEnd;
            }

            // Whole remaining paragraph fits on this line
            if (fitEnd >= paraAtomEnd) {
                LayoutLine line{};
                line.atomStart = pos;
                line.atomEnd   = paraAtomEnd;
                line.srcStart  = outAtoms[pos].srcPtr;
                line.srcEnd    = outAtoms[paraAtomEnd - 1].srcEnd;
                line.width     = MeasureAtomSpanWidth(outAtoms, pos, paraAtomEnd, interSp);
                line.hardBreak = true;
                outLines.push_back(line);
                break;
            }

            // Overflow occurred at fitEnd; determine best legal break point (early wrap / push-down kinsoku)
            size_t breakIdx = fitEnd;
            if (fitEnd == pos) {
                // Box is narrower than even a single character: force 1 character for forward progress
                breakIdx = pos + 1;
            } else {
                size_t b = fitEnd;
                while (b > pos && !CanBreakBefore(outAtoms, pos, b)) {
                    --b;
                }
                if (b > pos) {
                    // Guard: if breaking at b would leave < 25% of the line AND the unbreakable run
                    // starting at b alone exceeds maxWidth anyway (e.g. a 30-char URL), fall back to fitEnd.
                    const int leftW = MeasureAtomSpanWidth(outAtoms, pos, b, interSp);
                    bool useBacktrack = true;
                    if (b < fitEnd && leftW * 4 < maxWidth) {
                        size_t nextLegal = fitEnd + 1;
                        while (nextLegal < paraAtomEnd && !CanBreakBefore(outAtoms, b, nextLegal)) {
                            ++nextLegal;
                        }
                        if (MeasureAtomSpanWidth(outAtoms, b, nextLegal, interSp) > maxWidth) {
                            useBacktrack = false;
                        }
                    }
                    if (useBacktrack) {
                        breakIdx = b;
                    }
                }
            }

            // Trim trailing wrap spaces from the drawn span so lines look flush and centering is exact
            size_t drawEnd = breakIdx;
            while (drawEnd > pos && outAtoms[drawEnd - 1].ch == ' ') {
                --drawEnd;
            }

            LayoutLine line{};
            line.atomStart = pos;
            line.atomEnd   = drawEnd;
            line.srcStart  = outAtoms[pos].srcPtr;
            line.srcEnd    = (drawEnd > pos) ? outAtoms[drawEnd - 1].srcEnd : outAtoms[pos].srcPtr;
            line.width     = MeasureAtomSpanWidth(outAtoms, pos, drawEnd, interSp);
            line.hardBreak = false;
            outLines.push_back(line);

            // Advance to next line and swallow wrapping ASCII spaces (preserve intentional indentation after '\n')
            pos = breakIdx;
            while (pos < paraAtomEnd && outAtoms[pos].ch == ' ') {
                ++pos;
            }
        }
    };

    size_t paraAtomStart = 0;
    const char* paraSrcStart = p;

    while (true) {
        const bool limitHit = (maxChars >= 0 && charsRead >= maxChars);
        const uint8_t peek = static_cast<uint8_t>(*p);
        const bool isEnd = limitHit || peek == 0 || peek == 0x1A;
        const bool isNl  = (!isEnd && peek == '\n');

        if (isEnd || isNl) {
            flushParagraph(paraAtomStart, paraSrcStart, isNl);
            if (isEnd) {
                break;
            }
            ++p; // consume '\n'
            ++charsRead;
            paraAtomStart = outAtoms.size();
            paraSrcStart  = p;
            pendingHlPtr  = nullptr;
            continue;
        }

        const char* charStart = p;
        const char* nextP = nullptr;
        uint16_t ch = DecodeGbkChar(p, &nextP);
        p = nextP;
        ++charsRead;

        if (ch == '\r') {
            continue;
        }

        if (parseHighlight && ch == '_') {
            if (!pendingHlPtr) {
                pendingHlPtr = charStart;
            }
            inHighlight = !inHighlight;
            continue;
        }

        if (forceUpper) {
            ch = AsciiToUpper(ch);
        }

        LayoutAtom atom{};
        atom.srcPtr    = pendingHlPtr ? pendingHlPtr : charStart;
        atom.srcEnd    = nextP;
        atom.ch        = ch;
        atom.width     = measureChar(ch);
        atom.highlight = inHighlight;
        outAtoms.push_back(atom);
        pendingHlPtr = nullptr;
    }

    return p;
}

} // namespace re2zh

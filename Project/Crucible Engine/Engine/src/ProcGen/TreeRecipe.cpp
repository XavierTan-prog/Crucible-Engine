/*!
 * \file    TreeRecipe.cpp
 * \author  Jean David Vidal Cruzado (jeandavidvidal.c@digipen.edu)
 * \date    6 December 2026
 * \version 1.1
 *
 * \brief   Reading and writing tree recipe files (see TreeRecipe.h).
 *
 * \details
 *   Reading goes through RecipeReader, which knows the path of the field
 *   it is on ("crown.radius") so every warning names it, and which lists
 *   the keys each section expects so a misspelt key is reported instead
 *   of silently ignored. Each section's reader mirrors its struct field
 *   by field, with the limits each value is clamped to.
 *
 *   The file may hold // comments and trailing commas (rapidjson's
 *   relaxed mode); saving writes plain JSON, so comments are not kept.
 *
 * \par AI assistance
 *   Drafted with Claude (Anthropic) to the author's design; reviewed and
 *   tested by the author.
 *
 * \par History
 *   - v1.0  first version: format v1
 *   - v1.1  TreeRecipe::far renamed farDetail (<windows.h> defines `far`); the file
 *           key stays "far"
 */
#include "ProcGen/TreeRecipe.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <cstdio>
#include <fstream>
#include <initializer_list>
#include <iterator>
#include <sstream>
#include <system_error>

#include <rapidjson/document.h>
#include <rapidjson/error/en.h>
#include <rapidjson/prettywriter.h>
#include <rapidjson/stringbuffer.h>

namespace Crucible::ProcGen {

    namespace {

        using Value = rapidjson::Value;

        // ------------------------------------------------------------------------------------ //
        //  Colours

        float SrgbToLinear(float c) { return c <= 0.04045f ? c / 12.92f : std::pow((c + 0.055f) / 1.055f, 2.4f); }
        float LinearToSrgb(float c) { return c <= 0.0031308f ? c * 12.92f : 1.055f * std::pow(c, 1.0f / 2.4f) - 0.055f; }

        int HexDigit(char c) {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        char const* ShapeName(CrownShape shape) {
            switch (shape) {
            case CrownShape::Cones: return "cones";
            case CrownShape::None:  return "none";
            default:                return "blobs";
            }
        }

        // ------------------------------------------------------------------------------------ //
        //  Reading

        // Reads one JSON object's fields, warning by field path ("trunk.height").
        class RecipeReader {
        public:
            RecipeReader(Value const& object, std::string prefix, std::vector<std::string>& warnings)
                : m_object(object), m_prefix(std::move(prefix)), m_warnings(warnings) {}

            // Warns about every key not in `known` (a typo, or a field from a newer format).
            void CheckKeys(std::initializer_list<char const*> known) const {
                for (auto it = m_object.MemberBegin(); it != m_object.MemberEnd(); ++it) {
                    std::string const key = it->name.GetString();
                    bool found = false;
                    for (char const* k : known) found = found || key == k;
                    if (!found) Warn(key, "unknown key, ignored (misspelt?)");
                }
            }

            // A sub-object (a section): null and a warning if it's missing or not an object.
            Value const* Section(char const* key) const {
                auto const it = m_object.FindMember(key);
                if (it == m_object.MemberEnd()) { Warn(key, "missing section, defaults used"); return nullptr; }
                if (!it->value.IsObject()) { Warn(key, "not an object, defaults used"); return nullptr; }
                return &it->value;
            }

            void Float(char const* key, float& out, float lo, float hi) const {
                Value const* v = Find(key);
                if (!v) return;
                if (!v->IsNumber()) { Warn(key, "not a number, default kept"); return; }
                out = Clamp(key, static_cast<float>(v->GetDouble()), lo, hi);
            }

            void Int(char const* key, int& out, int lo, int hi) const {
                Value const* v = Find(key);
                if (!v) return;
                if (!v->IsNumber()) { Warn(key, "not a number, default kept"); return; }
                double const d = v->GetDouble();
                if (d != std::floor(d)) Warn(key, "not a whole number, rounded");
                out = ClampInt(key, static_cast<int>(std::lround(d)), lo, hi);
            }

            void Bool(char const* key, bool& out) const {
                Value const* v = Find(key);
                if (!v) return;
                if (!v->IsBool()) { Warn(key, "not true/false, default kept"); return; }
                out = v->GetBool();
            }

            // One number (fixed) or [min, max].
            void Range(char const* key, FloatRange& out, float lo, float hi) const {
                Value const* v = Find(key);
                if (!v) return;
                float a = 0.0f, b = 0.0f;
                if (v->IsNumber()) a = b = static_cast<float>(v->GetDouble());
                else if (v->IsArray() && v->Size() == 2 && (*v)[0].IsNumber() && (*v)[1].IsNumber()) {
                    a = static_cast<float>((*v)[0].GetDouble());
                    b = static_cast<float>((*v)[1].GetDouble());
                }
                else { Warn(key, "not a number or [min, max], default kept"); return; }
                if (b < a) { Warn(key, "min above max, swapped"); std::swap(a, b); }
                out.min = Clamp(key, a, lo, hi);
                out.max = Clamp(key, b, lo, hi);
            }

            void Range(char const* key, IntRange& out, int lo, int hi) const {
                Value const* v = Find(key);
                if (!v) return;
                int a = 0, b = 0;
                if (v->IsNumber()) a = b = static_cast<int>(std::lround(v->GetDouble()));
                else if (v->IsArray() && v->Size() == 2 && (*v)[0].IsNumber() && (*v)[1].IsNumber()) {
                    a = static_cast<int>(std::lround((*v)[0].GetDouble()));
                    b = static_cast<int>(std::lround((*v)[1].GetDouble()));
                }
                else { Warn(key, "not a number or [min, max], default kept"); return; }
                if (b < a) { Warn(key, "min above max, swapped"); std::swap(a, b); }
                out.min = ClampInt(key, a, lo, hi);
                out.max = ClampInt(key, b, lo, hi);
            }

            // One of `names`; `out` is the index into them.
            int Choice(char const* key, int current, std::initializer_list<char const*> names) const {
                Value const* v = Find(key);
                if (!v) return current;
                if (v->IsString()) {
                    int i = 0;
                    for (char const* n : names) { if (std::string(v->GetString()) == n) return i; ++i; }
                }
                std::string list;
                for (char const* n : names) list += (list.empty() ? "" : ", ") + std::string(n);
                Warn(key, "not one of " + list + ", default kept");
                return current;
            }

            // A list of "#RRGGBB" colours (an empty list keeps the default).
            void Colours(char const* key, std::vector<glm::vec3>& out) const {
                Value const* v = Find(key);
                if (!v) return;
                if (!v->IsArray()) { Warn(key, "not a list of \"#RRGGBB\" colours, default kept"); return; }
                std::vector<glm::vec3> colours;
                for (auto const& item : v->GetArray()) {
                    glm::vec3 c{};
                    if (item.IsString() && HexToLinear(item.GetString(), c)) colours.push_back(c);
                    else Warn(key, "a colour that isn't \"#RRGGBB\", skipped");
                }
                out = std::move(colours);
            }

            void Colour(char const* key, glm::vec3& out) const {
                Value const* v = Find(key);
                if (!v) return;
                glm::vec3 c{};
                if (v->IsString() && HexToLinear(v->GetString(), c)) out = c;
                else Warn(key, "not \"#RRGGBB\", default kept");
            }

            void Seeds(char const* key, std::vector<std::uint32_t>& out) const {
                Value const* v = Find(key);
                if (!v) return;
                if (!v->IsArray()) { Warn(key, "not a list of seeds, default kept"); return; }
                std::vector<std::uint32_t> seeds;
                for (auto const& item : v->GetArray()) {
                    if (item.IsUint()) {
                        std::uint32_t const s = item.GetUint();
                        if (std::find(seeds.begin(), seeds.end(), s) == seeds.end()) seeds.push_back(s);
                        else Warn(key, "seed " + std::to_string(s) + " listed twice, kept once");
                    }
                    else Warn(key, "a seed that isn't a whole number 0..4294967295, skipped");
                }
                out = std::move(seeds);
            }

        private:
            Value const* Find(char const* key) const {
                auto const it = m_object.FindMember(key);
                if (it == m_object.MemberEnd()) { Warn(key, "missing, default used"); return nullptr; }
                return &it->value;
            }

            float Clamp(char const* key, float value, float lo, float hi) const {
                if (!std::isfinite(value)) { Warn(key, "not a finite number, set to " + Num(lo)); return lo; }
                if (value < lo || value > hi) {
                    float const c = std::clamp(value, lo, hi);
                    Warn(key, Num(value) + " outside " + Num(lo) + ".." + Num(hi) + ", clamped to " + Num(c));
                    return c;
                }
                return value;
            }

            int ClampInt(char const* key, int value, int lo, int hi) const {
                if (value < lo || value > hi) {
                    int const c = std::clamp(value, lo, hi);
                    Warn(key, std::to_string(value) + " outside " + std::to_string(lo) + ".." + std::to_string(hi) +
                              ", clamped to " + std::to_string(c));
                    return c;
                }
                return value;
            }

            static std::string Num(float v) {
                std::ostringstream s;
                s << v;
                return s.str();
            }

            void Warn(std::string const& key, std::string const& what) const {
                m_warnings.push_back((m_prefix.empty() ? key : m_prefix + "." + key) + ": " + what);
            }

            Value const&              m_object;
            std::string               m_prefix;
            std::vector<std::string>& m_warnings;
        };

        void ReadTrunk(RecipeReader const& r, TrunkParams& t) {
            r.CheckKeys({ "height", "visible", "radius", "taper", "bend", "segments", "sides", "sink" });
            r.Range("height", t.height, 0.1f, 100.0f);
            r.Float("visible", t.visible, 0.05f, 1.0f);
            r.Range("radius", t.radius, 0.01f, 10.0f);
            r.Float("taper", t.taper, 0.0f, 1.0f);
            r.Float("bend", t.bend, 0.0f, 1.0f);
            r.Int("segments", t.segments, 1, 16);
            r.Int("sides", t.sides, 3, 16);
            r.Float("sink", t.sink, 0.0f, 5.0f);
        }

        void ReadBranches(RecipeReader const& r, BranchParams& b) {
            r.CheckKeys({ "count", "from", "length", "shorterUp", "angle", "radius", "bend", "sides" });
            r.Range("count", b.count, 0, 32);
            r.Range("from", b.from, 0.0f, 1.0f);
            r.Range("length", b.length, 0.01f, 50.0f);
            r.Float("shorterUp", b.shorterUp, 0.0f, 1.0f);
            r.Range("angle", b.angle, -90.0f, 90.0f);
            r.Float("radius", b.radius, 0.01f, 1.0f);
            r.Float("bend", b.bend, 0.0f, 1.0f);
            r.Int("sides", b.sides, 3, 16);
        }

        void ReadCrown(RecipeReader const& r, CrownParams& c) {
            r.CheckKeys({ "shape", "attach", "count", "start", "radius", "shrink", "rimDip", "spread", "sideScale",
                          "squash", "lumpiness", "sides", "subdivisions" });
            c.shape  = static_cast<CrownShape>(r.Choice("shape", static_cast<int>(c.shape), { "cones", "blobs", "none" }));
            c.attach = static_cast<CrownAttach>(r.Choice("attach", static_cast<int>(c.attach), { "trunkTop", "branchTips" }));
            r.Range("count", c.count, 0, 32);
            r.Range("start", c.start, 0.0f, 1.0f);
            r.Range("radius", c.radius, 0.01f, 50.0f);
            r.Float("shrink", c.shrink, 0.0f, 1.0f);
            r.Float("rimDip", c.rimDip, 0.0f, 1.0f);
            r.Range("spread", c.spread, 0.0f, 50.0f);
            r.Range("sideScale", c.sideScale, 0.01f, 2.0f);
            r.Range("squash", c.squash, 0.05f, 4.0f);
            r.Float("lumpiness", c.lumpiness, 0.0f, 1.0f);
            r.Int("sides", c.sides, 3, 32);
            r.Int("subdivisions", c.subdivisions, 0, 3);
        }

        void ReadColour(RecipeReader const& r, ColourParams& c) {
            r.CheckKeys({ "bark", "leaf", "variation", "underside", "ember" });
            r.Colours("bark", c.bark);
            r.Colours("leaf", c.leaf);
            r.Float("variation", c.variation, 0.0f, 0.5f);
            r.Float("underside", c.underside, 0.0f, 1.0f);
            // "ember" is a section of its own: ParseTreeRecipe reads it.
        }

        void ReadFar(RecipeReader const& r, FarParams& f) {
            r.CheckKeys({ "sides", "trunkSegments", "branchCount", "crownCount", "crownSides", "crownSubdivisions" });
            r.Int("sides", f.sides, 3, 16);
            r.Int("trunkSegments", f.trunkSegments, 1, 16);
            r.Int("branchCount", f.branchCount, 0, 32);
            r.Int("crownCount", f.crownCount, 0, 32);
            r.Int("crownSides", f.crownSides, 3, 32);
            r.Int("crownSubdivisions", f.crownSubdivisions, 0, 3);
        }

        void ReadVariants(RecipeReader const& r, VariantParams& v) {
            r.CheckKeys({ "approvedSeeds", "useRandom", "randomCount" });
            r.Seeds("approvedSeeds", v.approvedSeeds);
            r.Bool("useRandom", v.useRandom);
            r.Int("randomCount", v.randomCount, 1, 64);
        }

        // ------------------------------------------------------------------------------------ //
        //  Writing

        using Writer = rapidjson::PrettyWriter<rapidjson::StringBuffer>;

        // A float as its shortest text that reads back as the same float (0.26, not 0.2599 or
        // 0.25999999046): rapidjson would write it as a double, and its decimal limit truncates.
        void Number(Writer& w, float value) {
            char text[32];
            auto const result = std::to_chars(text, text + sizeof text, value);
            w.RawValue(text, static_cast<std::size_t>(result.ptr - text), rapidjson::kNumberType);
        }

        void Put(Writer& w, char const* key, float value) { w.Key(key); Number(w, value); }
        void Put(Writer& w, char const* key, int value)   { w.Key(key); w.Int(value); }
        void Put(Writer& w, char const* key, bool value)  { w.Key(key); w.Bool(value); }
        void Put(Writer& w, char const* key, char const* value) { w.Key(key); w.String(value); }

        void Put(Writer& w, char const* key, FloatRange const& r) {
            w.Key(key);
            if (r.min == r.max) { Number(w, r.min); return; }
            w.StartArray(); Number(w, r.min); Number(w, r.max); w.EndArray();
        }

        void Put(Writer& w, char const* key, IntRange const& r) {
            w.Key(key);
            if (r.min == r.max) { w.Int(r.min); return; }
            w.StartArray(); w.Int(r.min); w.Int(r.max); w.EndArray();
        }

        void Put(Writer& w, char const* key, std::vector<glm::vec3> const& colours) {
            w.Key(key);
            w.StartArray();
            for (glm::vec3 const& c : colours) w.String(LinearToHex(c).c_str());
            w.EndArray();
        }

    }   // anonymous namespace

    // ---------------------------------------------------------------------------------------- //
    //  Colours

    bool HexToLinear(std::string const& hex, glm::vec3& linear) {
        if (hex.size() != 7 || hex[0] != '#') return false;
        float channels[3];
        for (std::size_t i = 0; i < 3; ++i) {
            int const hi = HexDigit(hex[1 + i * 2]), lo = HexDigit(hex[2 + i * 2]);
            if (hi < 0 || lo < 0) return false;
            channels[i] = SrgbToLinear(static_cast<float>(hi * 16 + lo) / 255.0f);
        }
        linear = { channels[0], channels[1], channels[2] };
        return true;
    }

    std::string LinearToHex(glm::vec3 const& linear) {
        char text[8];
        int bytes[3];
        for (int i = 0; i < 3; ++i) {
            float const s = LinearToSrgb(std::clamp(linear[i], 0.0f, 1.0f));
            bytes[i] = std::clamp(static_cast<int>(std::lround(s * 255.0f)), 0, 255);
        }
        std::snprintf(text, sizeof text, "#%02X%02X%02X", bytes[0], bytes[1], bytes[2]);
        return text;
    }

    // ---------------------------------------------------------------------------------------- //
    //  Load

    bool ParseTreeRecipe(std::string const& json, std::string const& fallbackName, TreeRecipe& out,
                         std::vector<std::string>& warnings) {
        out = TreeRecipe{};
        out.name = fallbackName.empty() ? out.name : fallbackName;

        rapidjson::Document doc;
        doc.Parse<rapidjson::kParseCommentsFlag | rapidjson::kParseTrailingCommasFlag>(json.c_str(), json.size());
        if (doc.HasParseError()) {
            warnings.push_back("not valid JSON at character " + std::to_string(doc.GetErrorOffset()) + ": " +
                               rapidjson::GetParseError_En(doc.GetParseError()));
            return false;
        }
        if (!doc.IsObject()) { warnings.push_back("not a JSON object"); return false; }

        auto const generator = doc.FindMember("generator");
        if (generator == doc.MemberEnd() || !generator->value.IsString() ||
            std::string(generator->value.GetString()) != "Tree") {
            warnings.push_back("not a tree recipe (\"generator\": \"Tree\" missing)");
            return false;
        }

        RecipeReader const root(doc, "", warnings);
        root.CheckKeys({ "generator", "name", "version", "trunk", "branches", "crown", "colour", "far",
                         "collider", "maxTriangles", "variants" });

        auto const name = doc.FindMember("name");
        if (name != doc.MemberEnd() && name->value.IsString() && name->value.GetStringLength() > 0)
            out.name = name->value.GetString();
        else
            warnings.push_back("name: missing, \"" + out.name + "\" used");

        root.Int("version", out.version, 1, 1000);
        if (out.version > kTreeRecipeVersion)
            warnings.push_back("version: " + std::to_string(out.version) + " is newer than this engine reads (" +
                               std::to_string(kTreeRecipeVersion) + "); newer fields are ignored");

        if (Value const* s = root.Section("trunk"))    ReadTrunk(RecipeReader(*s, "trunk", warnings), out.trunk);
        if (Value const* s = root.Section("branches")) ReadBranches(RecipeReader(*s, "branches", warnings), out.branches);
        if (Value const* s = root.Section("crown"))    ReadCrown(RecipeReader(*s, "crown", warnings), out.crown);
        if (Value const* s = root.Section("colour")) {
            RecipeReader const colour(*s, "colour", warnings);
            ReadColour(colour, out.colour);
            if (Value const* e = colour.Section("ember")) {
                RecipeReader const ember(*e, "colour.ember", warnings);
                ember.CheckKeys({ "colour", "share" });
                ember.Colour("colour", out.colour.ember);
                ember.Float("share", out.colour.emberShare, 0.0f, 1.0f);
            }
        }
        if (Value const* s = root.Section("far"))      ReadFar(RecipeReader(*s, "far", warnings), out.farDetail);
        out.collider = static_cast<ColliderMode>(root.Choice("collider", static_cast<int>(out.collider), { "auto", "none" }));
        root.Int("maxTriangles", out.maxTriangles, 0, 1000000);
        if (Value const* s = root.Section("variants")) ReadVariants(RecipeReader(*s, "variants", warnings), out.variants);

        // Rules across fields.
        if (out.colour.bark.empty()) {
            out.colour.bark.push_back({ 0.33f, 0.22f, 0.14f });
            warnings.push_back("colour.bark: no colours, a default brown used");
        }
        if (out.crown.shape != CrownShape::None && out.crown.count.max > 0 && out.colour.leaf.empty()) {
            out.colour.leaf.push_back({ 0.25f, 0.47f, 0.18f });
            warnings.push_back("colour.leaf: the crown has leaves but no leaf colours, a default green used");
        }
        if (out.crown.attach == CrownAttach::BranchTips && out.branches.count.max == 0)
            warnings.push_back("crown.attach: \"branchTips\" but branches.count is 0, so the crown is empty");
        if (!out.variants.useRandom && out.variants.approvedSeeds.empty())
            warnings.push_back("variants: no approved seeds and useRandom is false, so the game has no trees to "
                               "place (approve some in the preview)");
        return true;
    }

    bool LoadTreeRecipe(std::filesystem::path const& path, TreeRecipe& out, std::vector<std::string>& warnings) {
        std::ifstream file(path, std::ios::binary);
        if (!file) {
            warnings.push_back("can't open " + path.string());
            return false;
        }
        std::string const text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        return ParseTreeRecipe(text, path.stem().string(), out, warnings);
    }

    // ---------------------------------------------------------------------------------------- //
    //  Save

    std::string WriteTreeRecipe(TreeRecipe const& recipe) {
        rapidjson::StringBuffer buffer;
        Writer w(buffer);
        w.SetIndent(' ', 2);
        w.SetFormatOptions(rapidjson::kFormatSingleLineArray);   // [min, max] and colour lists on one line

        w.StartObject();
        Put(w, "generator", "Tree");
        Put(w, "name", recipe.name.c_str());
        Put(w, "version", kTreeRecipeVersion);

        w.Key("trunk"); w.StartObject();
        Put(w, "height", recipe.trunk.height);   Put(w, "visible", recipe.trunk.visible);
        Put(w, "radius", recipe.trunk.radius);   Put(w, "taper", recipe.trunk.taper);
        Put(w, "bend", recipe.trunk.bend);       Put(w, "segments", recipe.trunk.segments);
        Put(w, "sides", recipe.trunk.sides);     Put(w, "sink", recipe.trunk.sink);
        w.EndObject();

        w.Key("branches"); w.StartObject();
        Put(w, "count", recipe.branches.count);         Put(w, "from", recipe.branches.from);
        Put(w, "length", recipe.branches.length);       Put(w, "shorterUp", recipe.branches.shorterUp);
        Put(w, "angle", recipe.branches.angle);         Put(w, "radius", recipe.branches.radius);
        Put(w, "bend", recipe.branches.bend);           Put(w, "sides", recipe.branches.sides);
        w.EndObject();

        w.Key("crown"); w.StartObject();
        Put(w, "shape", ShapeName(recipe.crown.shape));
        Put(w, "attach", recipe.crown.attach == CrownAttach::BranchTips ? "branchTips" : "trunkTop");
        Put(w, "count", recipe.crown.count);            Put(w, "start", recipe.crown.start);
        Put(w, "radius", recipe.crown.radius);          Put(w, "shrink", recipe.crown.shrink);
        Put(w, "rimDip", recipe.crown.rimDip);          Put(w, "spread", recipe.crown.spread);
        Put(w, "sideScale", recipe.crown.sideScale);    Put(w, "squash", recipe.crown.squash);
        Put(w, "lumpiness", recipe.crown.lumpiness);    Put(w, "sides", recipe.crown.sides);
        Put(w, "subdivisions", recipe.crown.subdivisions);
        w.EndObject();

        w.Key("colour"); w.StartObject();
        Put(w, "bark", recipe.colour.bark);
        Put(w, "leaf", recipe.colour.leaf);
        Put(w, "variation", recipe.colour.variation);
        Put(w, "underside", recipe.colour.underside);
        w.Key("ember"); w.StartObject();
        Put(w, "colour", LinearToHex(recipe.colour.ember).c_str());
        Put(w, "share", recipe.colour.emberShare);
        w.EndObject();
        w.EndObject();

        w.Key("far"); w.StartObject();
        Put(w, "sides", recipe.farDetail.sides);              Put(w, "trunkSegments", recipe.farDetail.trunkSegments);
        Put(w, "branchCount", recipe.farDetail.branchCount);  Put(w, "crownCount", recipe.farDetail.crownCount);
        Put(w, "crownSides", recipe.farDetail.crownSides);    Put(w, "crownSubdivisions", recipe.farDetail.crownSubdivisions);
        w.EndObject();

        Put(w, "collider", recipe.collider == ColliderMode::None ? "none" : "auto");
        Put(w, "maxTriangles", recipe.maxTriangles);

        w.Key("variants"); w.StartObject();
        w.Key("approvedSeeds");
        w.StartArray();
        for (std::uint32_t s : recipe.variants.approvedSeeds) w.Uint(s);
        w.EndArray();
        Put(w, "useRandom", recipe.variants.useRandom);
        Put(w, "randomCount", recipe.variants.randomCount);
        w.EndObject();

        w.EndObject();
        return std::string(buffer.GetString(), buffer.GetSize()) + "\n";
    }

    bool SaveTreeRecipe(std::filesystem::path const& path, TreeRecipe const& recipe) {
        std::filesystem::path temp = path;
        temp += ".tmp";
        {
            std::ofstream file(temp, std::ios::binary | std::ios::trunc);
            if (!file) return false;
            std::string const text = WriteTreeRecipe(recipe);
            file.write(text.data(), static_cast<std::streamsize>(text.size()));
            if (!file) return false;
        }   // closed (flushed) here, before the rename
        std::error_code error;
        std::filesystem::rename(temp, path, error);
        if (error) {
            std::filesystem::remove(temp, error);
            return false;
        }
        return true;
    }

}   // namespace Crucible::ProcGen

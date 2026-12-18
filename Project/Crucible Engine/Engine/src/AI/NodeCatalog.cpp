/*************************************************************************
* \file:         NodeCatalog.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          5 November 2026
* \version       1.1
* \brief
*                Asking C# for the node types, and reading its answer.
*
* \history
*    -v1.0       first version
*    -v1.1       Choices: a [Choices] field's values, from C#
*
**************************************************************************/
#include "NodeCatalog.h"

// STL
#include <algorithm>   // std::min
#include <variant>

// rapidjson
#include <rapidjson/document.h>
#include <rapidjson/error/en.h>

// Crucible engine
#include "AI/NodeHostBridge.h"   // kScriptCoreAssembly, kProjectScriptsAssembly
#include "Diagnostics/Logger.h"
#include "Scripting/ScriptRuntime.h"

namespace Crucible {

    namespace {

        std::string String(const rapidjson::Value& in, const char* name) {

            const auto found = in.FindMember(name);
            return found != in.MemberEnd() && found->value.IsString() ? std::string(found->value.GetString()) : std::string();

        }   // String()

    }   // ANONYMOUS NAMESPACE

    NodeCatalog& NodeCatalog::Instance() {

        static NodeCatalog catalog;
        return catalog;

    }   // NodeCatalog::Instance()

    bool NodeCatalog::Refresh(ScriptRuntime& runtime) {

        if (!runtime.IsRunning()) return false;   // no C#: keep what we have (normally nothing)

        // The engine's built-in nodes, and the designers' (optional: there may
        // be no project scripts yet). Loading an already loaded DLL is free.
        ScriptAssemblyHandle core{};
        ScriptAssemblyHandle project{};
        if (!runtime.LoadAssembly(kScriptCoreAssembly, core)) {
            CRU_WARN("NodeCatalog: could not load {}: {}", kScriptCoreAssembly, runtime.LastError());
            return false;
        }
        (void)runtime.LoadAssembly(kProjectScriptsAssembly, project);

        ScriptValue result;
        if (!runtime.InvokeStatic(core, "Crucible.AI", "NodeHost", "Catalog", {}, result)) {
            CRU_WARN("NodeCatalog: NodeHost.Catalog failed (rebuild the C# scripts?): {}", runtime.LastError());
            return false;
        }
        const std::string* json = std::get_if<std::string>(&result);
        if (!json) return false;

        rapidjson::Document document;
        document.Parse(json->c_str(), json->size());
        const auto nodes = document.IsObject() ? document.FindMember("nodes") : document.MemberEnd();
        if (document.HasParseError() || !document.IsObject() || nodes == document.MemberEnd() || !nodes->value.IsArray()) {
            CRU_WARN("NodeCatalog: C# sent a list that couldn't be read");
            return false;
        }

        std::vector<NodeTypeInfo> types;
        for (const rapidjson::Value& entry : nodes->value.GetArray()) {

            if (!entry.IsObject()) continue;
            NodeTypeInfo type;
            type.id          = String(entry, "id");
            type.className   = String(entry, "class");
            type.name        = String(entry, "name");
            type.story       = String(entry, "story");
            type.category    = String(entry, "category");
            type.description = String(entry, "description");
            type.kind        = String(entry, "kind");
            type.file        = String(entry, "file");
            if (type.id.empty()) continue;

            if (const auto fields = entry.FindMember("fields"); fields != entry.MemberEnd() && fields->value.IsArray()) {
                for (const rapidjson::Value& in : fields->value.GetArray()) {
                    if (!in.IsObject()) continue;
                    NodeFieldInfo field;
                    field.name  = String(in, "name");
                    field.label = String(in, "label");
                    field.type  = String(in, "type");
                    field.value = String(in, "value");
                    field.link  = String(in, "link");
                    if (const auto linkable = in.FindMember("linkable"); linkable != in.MemberEnd() && linkable->value.IsBool()) field.linkable = linkable->value.GetBool();
                    if (const auto choices = in.FindMember("choices"); choices != in.MemberEnd() && choices->value.IsBool()) field.choices = choices->value.GetBool();
                    if (const auto options = in.FindMember("options"); options != in.MemberEnd() && options->value.IsArray()) {
                        for (const rapidjson::Value& option : options->value.GetArray()) if (option.IsString()) field.options.emplace_back(option.GetString());
                    }
                    if (!field.name.empty()) type.fields.push_back(std::move(field));
                }
            }
            types.push_back(std::move(type));

        }

        m_types = std::move(types);
        ++m_revision;
        return true;

    }   // NodeCatalog::Refresh()

    std::vector<std::string> NodeCatalog::Choices(ScriptRuntime& runtime, std::string_view typeId,
                                                  std::string_view field, std::uint64_t graphAsset) const {

        std::vector<std::string> values;
        if (!runtime.IsRunning()) return values;
        ScriptAssemblyHandle core{};
        if (!runtime.LoadAssembly(kScriptCoreAssembly, core)) return values;

        ScriptValue result;
        const std::vector<ScriptValue> arguments{ std::string(typeId), std::string(field), std::to_string(graphAsset) };
        if (!runtime.InvokeStatic(core, "Crucible.AI", "NodeHost", "Choices", arguments, result)) {
            CRU_WARN("NodeCatalog: NodeHost.Choices failed: {}", runtime.LastError());
            return values;
        }
        const std::string* text = std::get_if<std::string>(&result);
        if (!text) return values;
        // One value per line.
        for (std::size_t at = 0; at < text->size();) {
            const std::size_t end = std::min(text->find('\n', at), text->size());
            if (end > at) values.emplace_back(text->substr(at, end - at));
            at = end + 1;
        }
        return values;

    }   // NodeCatalog::Choices()

}   // NAMESPACE CRUCIBLE

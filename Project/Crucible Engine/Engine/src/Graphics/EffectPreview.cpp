/* Start Header ************************************************************************/
/*!
\file       EffectPreview.cpp
\brief      The table of EffectPreview.h.
*/
/* End Header **************************************************************************/
#include "Graphics/EffectPreview.h"

namespace Crucible {

    std::vector<EffectPreview::Item>& EffectPreview::Items() {
        static std::vector<Item> items;
        return items;
    }

    void EffectPreview::Clear() { Items().clear(); }

    bool EffectPreview::Any() { return !Items().empty(); }

    void EffectPreview::Set(const Item& item) {
        for (Item& have : Items()) {
            if (have.entity == item.entity) { have = item; return; }
        }
        Items().push_back(item);
    }

    const EffectPreview::Item* EffectPreview::Find(Entity entity) {
        const std::vector<Item>& items = Items();
        if (items.empty()) { return nullptr; }
        for (const Item& item : items) {
            if (item.entity == entity) { return &item; }
        }
        return nullptr;
    }

}   // namespace Crucible

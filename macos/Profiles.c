#include "Profiles.h"
#include <ctype.h>
#include <string.h>
#include <strings.h>

static bool validUUID(const char *text) {
    if (strlen(text) != 36) return false;
    for (size_t i = 0; i < 36; ++i) {
        bool dash = i == 8 || i == 13 || i == 18 || i == 23;
        if (dash ? text[i] != '-' : !isxdigit((unsigned char)text[i])) return false;
    }
    return true;
}

static bool providerFamily(const char *provider, const char *prefix) {
    size_t n = strlen(prefix);
    return strncasecmp(provider, prefix, n) == 0 &&
           (provider[n] == '\0' || provider[n] == '.');
}

static bool recognized(const char *name, const char *provider) {
    if (*provider) {
        return providerFamily(provider, "su.ffg.happ") ||
               providerFamily(provider, "com.happ.www");
    }
    // Only fall back to an exact display name if no provider is advertised.
    const char *names[] = {"Happ", "Happ Plus", "Happ Lite", "Happ - Proxy Utility"};
    for (size_t i = 0; i < sizeof(names) / sizeof(*names); ++i) {
        if (strcasecmp(name, names[i]) == 0) return true;
    }
    return false;
}

static HTState status(const char *token) {
    if (!strcmp(token, "(Connected)")) return HTOn;
    if (!strcmp(token, "(Disconnected)")) return HTOff;
    if (!strcmp(token, "(Connecting)")) return HTStarting;
    if (!strcmp(token, "(Disconnecting)")) return HTStopping;
    return HTUnknown;
}

static bool parse(char *line, HTProfile *profile) {
    // The interface description between UUID and name is localized and padded.
    char *tail = NULL;
    const char *star = strtok_r(line, " \t", &tail);
    if (!star || strcmp(star, "*")) return false;
    const char *state = strtok_r(NULL, " \t", &tail);
    if (!state) return false;
    const char *uuid = strtok_r(NULL, " \t", &tail);
    if (!uuid || !validUUID(uuid) || !tail) return false;
    char *name = strchr(tail, '"');
    if (!name) return false;
    ++name;
    char *end = strrchr(name, '"');
    if (!end || end == name) return false;
    *end++ = '\0';
    end += strspn(end, " \t");
    if (strncmp(end, "[VPN", 4)) return false;
    end += 4;
    if (*end != ':' && *end != ']') return false;
    if (*end == ':') {
        ++end;
        if (*end == ']') return false;
    }
    char *close = strchr(end, ']');
    if (!close || close[1 + strspn(close + 1, " \t\r")] != '\0') return false;
    *close = '\0';
    if (close > end && (close[-1] == '.' || strstr(end, ".."))) return false;
    if (strlen(name) >= sizeof(profile->name) || strlen(end) >= sizeof(profile->provider))
        return false;
    memcpy(profile->uuid, uuid, 37);
    strcpy(profile->name, name);
    strcpy(profile->provider, end);
    profile->state = status(state);
    profile->happ = recognized(name, end);
    return true;
}

bool HTScan(char *text, HTList *result) {
    result->count = 0;
    if (!text || !*text) return false;
    char *next = NULL;
    for (char *line = strtok_r(text, "\n", &next); line; line = strtok_r(NULL, "\n", &next)) {
        HTProfile profile = {0};
        if (!parse(line, &profile)) continue;
        if (result->count == HTMaxProfiles) return false;
        for (size_t i = 0; i < result->count; ++i)
            if (!strcasecmp(result->profiles[i].uuid, profile.uuid)) return false;
        result->profiles[result->count++] = profile;
    }
    return true;
}

const HTProfile *HTSelect(const HTList *list, const char *selectedUUID) {
    const HTProfile *found = NULL;
    for (size_t i = 0; i < list->count; ++i) {
        const HTProfile *p = &list->profiles[i];
        if (selectedUUID && *selectedUUID) {
            if (!strcasecmp(p->uuid, selectedUUID)) return p;
        } else if (p->happ) {
            if (found) return NULL;
            found = p;
        }
    }
    return found;
}

bool HTCanClick(const HTGate *gate, const HTProfile *shown, double now) {
    return !gate->pending && now >= gate->nextClick && shown &&
           (shown->state == HTOn || shown->state == HTOff);
}

HTCommand HTDecide(const HTProfile *shown, const HTProfile *fresh) {
    if (!shown || !fresh || strcasecmp(shown->uuid, fresh->uuid) ||
        strcmp(shown->provider, fresh->provider) || strcmp(shown->name, fresh->name) ||
        shown->state != fresh->state)
        return HTNoAction;
    if (fresh->state == HTOff) return HTStart;
    if (fresh->state == HTOn) return HTStop;
    return HTNoAction;
}

void HTBegin(HTGate *gate, HTState before, double now) {
    gate->pending = true;
    gate->target = before == HTOn ? HTOff : HTOn;
    gate->nextClick = now + 1.25;
    gate->deadline = now + 12;
}

// Return false on timeout. A command's exit code never substitutes for status.
bool HTObserve(HTGate *gate, HTState state, double now) {
    if (!gate->pending) return true;
    if (state == gate->target) gate->pending = false;
    if (gate->pending && now >= gate->deadline) {
        gate->pending = false;
        return false;
    }
    return true;
}

int HTFrame(double elapsed) {
    if (!(elapsed >= 0 && elapsed < 0.48)) return 0;
    return 1 + (int)(elapsed * 25);
}

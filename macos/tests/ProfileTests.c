#include "../Profiles.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

// Synthetic scutil --nc list captures. No network or system VPN access.
#define HEADER "Available network connection services in the current set (*=enabled):\n"
#define ID_A "C0FFEE00-1234-4ABC-8DEF-000000000001"
#define ID_A_LOWER "c0ffee00-1234-4abc-8def-000000000001"
#define ID_B "AB123456-4321-4123-BEAD-000000000002"
#define ID_C "EEEE0001-ABCD-45EE-8800-000000000003"
#define HAPP_OFF "* (Disconnected)   " ID_A " VPN (Happ)         \"Happ\"       [VPN:su.ffg.happ]\n"
#define HAPP_ON  "* (Connected)      " ID_A " VPN (Happ)         \"Happ\"       [VPN:su.ffg.happ]\n"
#define OTHER    "* (Connected)      " ID_B " VPN (Office)       \"Office\"     [VPN:org.example.office]\n"
#define PLUS     "* (Connected)      " ID_C " VPN                \"Happ Plus\"  [VPN]\n"

static unsigned checks;
#define CHECK(expr) do { \
    ++checks; \
    if (!(expr)) { \
        fprintf(stderr, "%s:%d: %s\n", __FILE__, __LINE__, #expr); \
        exit(EXIT_FAILURE); \
    } \
} while (0)

static HTList scan(const char *capture) {
    HTList list = {0};
    char *copy = strdup(capture);
    CHECK(copy != NULL);
    CHECK(HTScan(copy, &list));
    free(copy);
    return list;
}

static void testSelection(void) {
    HTList list = scan(HEADER OTHER HAPP_OFF
        "  (Invalid)        " ID_C " VPN                \"Happ Lite\" [VPN]\n");
    CHECK(list.count == 2);
    const HTProfile *autoPick = HTSelect(&list, NULL);
    CHECK(autoPick == &list.profiles[1]);
    CHECK(autoPick->state == HTOff && autoPick->happ);
    CHECK(!strcmp(autoPick->provider, "su.ffg.happ"));
    CHECK(!strcmp(autoPick->name, "Happ"));
    CHECK(HTSelect(&list, "") == autoPick);
    CHECK(HTSelect(&list, ID_A_LOWER) == autoPick);
    CHECK(HTSelect(&list, ID_C) == NULL); // Never silently switch away from a saved ID.

    list = scan(HEADER HAPP_ON PLUS OTHER);
    CHECK(HTSelect(&list, NULL) == NULL);
    CHECK(HTSelect(&list, ID_C) == &list.profiles[1]);
    CHECK(HTSelect(&list, ID_A_LOWER) == &list.profiles[0]);

    list = scan(HEADER OTHER);
    CHECK(!list.profiles[0].happ);
    CHECK(HTSelect(&list, NULL) == NULL);
    CHECK(HTSelect(&list, ID_B) == &list.profiles[0]); // Explicit custom profile.
    list = scan(HEADER);
    CHECK(list.count == 0 && !HTSelect(&list, NULL));
}

static void testIdentity(void) {
    static const struct { const char *profile; bool happ; } cases[] = {
        { "\"Happ\" [VPN]", true },
        { "\"HAPP PLUS\" [VPN]", true },
        { "\"Happ Lite\" [VPN]", true },
        { "\"Happ - Proxy Utility\" [VPN]", true },
        { "\"Work\" [VPN:su.ffg.happ]", true },
        { "\"Москва\" [VPN:SU.FFG.HAPP.Tunnel]", true },
        { "\"Custom\" [VPN:com.happ.www]", true },
        { "\"Personal\" [VPN:com.happ.www.Provider]", true },
        { "\"Happ\" [VPN:org.example.office]", false },
        { "\"Happ\" [VPN:su.ffg.happy]", false },
        { "\"Happ\" [VPN:com.happ.www2]", false },
        { "\"Happ\" [VPN:org.su.ffg.happ]", false },
        { "\"Not Happ\" [VPN]", false },
        { "\"Happ Plus Backup\" [VPN]", false },
    };
    for (size_t i = 0; i < sizeof(cases) / sizeof(*cases); ++i) {
        char line[512];
        snprintf(line, sizeof(line), " \t*\t(Connected)\t" ID_A
                 " Виртуальная частная сеть\t%s \t\r\n", cases[i].profile);
        HTList list = scan(line);
        CHECK(list.count == 1);
        CHECK(list.profiles[0].happ == cases[i].happ);
        CHECK((HTSelect(&list, NULL) != NULL) == cases[i].happ);
    }
}

static void testMalformed(void) {
    HTList list = {0};
    char empty[] = "";
    CHECK(!HTScan(NULL, &list));
    CHECK(!HTScan(empty, &list));
    char duplicate[] = HAPP_ON "* (Disconnected) " ID_A_LOWER " VPN \"Happ\" [VPN]\n";
    CHECK(!HTScan(duplicate, &list));

    static const char *const ignored[] = {
        "*", "* (Connected)", "* (Connected) " ID_A,
        "* (Connected) ABC VPN \"Happ\" [VPN]",
        "* (Connected) X0FFEE00-1234-4ABC-8DEF-000000000001 VPN \"Happ\" [VPN]",
        "* (Connected) C0FFEE00x1234-4ABC-8DEF-000000000001 VPN \"Happ\" [VPN]",
        "* (Connected) " ID_A " VPN \"Happ [VPN]",
        "* (Connected) " ID_A " VPN \"\" [VPN]",
        "* (Connected) " ID_A " VPN \"Happ\" [VPN",
        "* (Connected) " ID_A " VPN \"Happ\" [VPN:su.ffg.happ] extra",
        "* (Connected) " ID_A " VPN \"Happ\" [VPNX]",
        "* (Connected) " ID_A " PPP \"Happ\" [PPP:L2TP]",
        "* (Connected) " ID_A " VPN \"Happ\" [VPN:]",
        "* (Connected) " ID_A " VPN \"Happ\" [VPN:su.ffg.happ.]",
        "* (Connected) " ID_A " VPN \"Happ\" [VPN:su.ffg.happ..Tunnel]",
    };
    for (size_t i = 0; i < sizeof(ignored) / sizeof(*ignored); ++i) {
        list = scan(ignored[i]);
        CHECK(list.count == 0);
    }
    char longField[257], row[512];
    memset(longField, 'X', sizeof(longField) - 1);
    longField[sizeof(longField) - 1] = '\0';
    snprintf(row, sizeof(row), "* (Connected) " ID_A " VPN \"%s\" [VPN:su.ffg.happ]", longField);
    CHECK(scan(row).count == 0);
    snprintf(row, sizeof(row), "* (Connected) " ID_A " VPN \"Happ\" [VPN:%s]", longField);
    CHECK(scan(row).count == 0);
}

static void testCapacity(void) {
    char rows[(HTMaxProfiles + 1) * 96];
    size_t used = 0;
    for (unsigned i = 0; i <= HTMaxProfiles; ++i) {
        int n = snprintf(rows + used, sizeof(rows) - used,
                         "* (Connected) %08X-1234-4ABC-8DEF-000000000001 VPN \"Happ\" [VPN]\n", i);
        CHECK(n > 0 && (size_t)n < sizeof(rows) - used);
        used += (size_t)n;
        if (i + 1 == HTMaxProfiles) CHECK(scan(rows).count == HTMaxProfiles);
    }
    HTList list = {0};
    CHECK(!HTScan(rows, &list));
}

static void testClickRevalidation(void) {
    HTProfile off = scan(HAPP_OFF).profiles[0];
    HTProfile on = scan(HAPP_ON).profiles[0];
    CHECK(HTDecide(&off, &off) == HTStart);
    CHECK(HTDecide(&on, &on) == HTStop);
    CHECK(HTDecide(NULL, &on) == HTNoAction);
    CHECK(HTDecide(&off, NULL) == HTNoAction);
    CHECK(HTDecide(&off, &on) == HTNoAction);
    CHECK(HTDecide(&on, &off) == HTNoAction);

    HTList changed = scan(HAPP_OFF PLUS);
    CHECK(HTDecide(&off, HTSelect(&changed, NULL)) == HTNoAction);
    CHECK(HTDecide(&off, HTSelect(&changed, ID_A)) == HTStart);
    HTProfile fresh = off;
    strcpy(fresh.uuid, ID_A_LOWER);
    CHECK(HTDecide(&off, &fresh) == HTStart);
    strcpy(fresh.uuid, ID_B);
    CHECK(HTDecide(&off, &fresh) == HTNoAction);
    fresh = off;
    strcpy(fresh.provider, "org.example.office");
    CHECK(HTDecide(&off, &fresh) == HTNoAction);
    fresh = off;
    strcpy(fresh.name, "Office");
    CHECK(HTDecide(&off, &fresh) == HTNoAction);
    HTProfile renamed = scan("* (Connected) " ID_C " VPN \"Office\" [VPN]").profiles[0];
    CHECK(HTDecide(HTSelect(&changed, ID_C), &renamed) == HTNoAction);

    static const struct { const char *token; HTState state; } transient[] = {
        { "(Connecting)", HTStarting }, { "(Disconnecting)", HTStopping },
        { "(Invalid)", HTUnknown }, { "(Unknown)", HTUnknown },
        { "(Reasserting)", HTUnknown }, { "(NotConnected)", HTUnknown },
    };
    HTGate gate = {0};
    CHECK(!HTCanClick(&gate, NULL, 0));
    for (size_t i = 0; i < sizeof(transient) / sizeof(*transient); ++i) {
        char line[160];
        snprintf(line, sizeof(line), "* %s " ID_A " VPN \"Happ\" [VPN:su.ffg.happ]", transient[i].token);
        HTList list = scan(line);
        const HTProfile *transition = HTSelect(&list, NULL);
        CHECK(transition && transition->state == transient[i].state);
        CHECK(!HTCanClick(&gate, transition, 0));
        CHECK(HTDecide(&on, transition) == HTNoAction);
        CHECK(HTDecide(transition, transition) == HTNoAction);
    }
}

static void testGate(void) {
    HTGate gate = {0};
    HTProfile off = scan(HAPP_OFF).profiles[0];
    HTProfile on = scan(HAPP_ON).profiles[0];
    CHECK(HTCanClick(&gate, &off, 10));
    HTBegin(&gate, HTOff, 10);
    CHECK(gate.pending && gate.target == HTOn);
    CHECK(HTObserve(&gate, HTStarting, 10.1) && gate.pending);
    CHECK(HTObserve(&gate, HTOn, 10.2) && !gate.pending);
    CHECK(!HTCanClick(&gate, &on, 11.249));
    CHECK(HTCanClick(&gate, &on, 11.25));

    HTBegin(&gate, HTOn, 12);
    CHECK(gate.pending && gate.target == HTOff);
    CHECK(HTObserve(&gate, HTStopping, 13) && gate.pending);
    CHECK(!HTCanClick(&gate, &on, 14));
    CHECK(HTObserve(&gate, HTOff, 15) && !gate.pending);
    CHECK(HTCanClick(&gate, &off, 15));

    HTBegin(&gate, HTOff, 20);
    CHECK(HTObserve(&gate, HTUnknown, 25) && gate.pending);
    CHECK(HTObserve(&gate, HTOff, 31.999) && gate.pending);
    CHECK(!HTObserve(&gate, HTStarting, 32) && !gate.pending);
    CHECK(HTObserve(&gate, HTOff, 33)); // Timeout reported once.
    CHECK(HTCanClick(&gate, &off, 33));
}

static void testAnimation(void) {
    CHECK(HTFrame(-1) == 0 && HTFrame(NAN) == 0 && HTFrame(INFINITY) == 0);
    CHECK(HTFrame(0) == 1);
    for (int i = 0; i < 12; ++i) CHECK(HTFrame((i + 0.5) / 25) == i + 1);
    CHECK(HTFrame(0.479999) == 12);
    CHECK(HTFrame(0.48) == 0 && HTFrame(1) == 0);
}

int main(void) {
    testSelection();
    testIdentity();
    testMalformed();
    testCapacity();
    testClickRevalidation();
    testGate();
    testAnimation();
    printf("Profile tests passed (%u checks).\n", checks);
    return EXIT_SUCCESS;
}

#ifndef HAPP_TRAY_PROFILES_H
#define HAPP_TRAY_PROFILES_H

#include <stdbool.h>
#include <stddef.h>

enum { HTMaxProfiles = 128 };
typedef enum { HTUnknown, HTOff, HTOn, HTStarting, HTStopping } HTState;
typedef enum { HTNoAction, HTStart, HTStop } HTCommand;
typedef struct {
    char uuid[37];
    char name[256];
    char provider[256];
    HTState state;
    bool happ;
} HTProfile;

typedef struct {
    HTProfile profiles[HTMaxProfiles];
    size_t count;
} HTList;

typedef struct {
    bool pending;
    HTState target;
    double deadline;
    double nextClick;
} HTGate;

// Parse the enabled VPN services in a mutable copy of 'scutil --nc list'.
bool HTScan(char *text, HTList *result);
const HTProfile *HTSelect(const HTList *list, const char *selectedUUID);
bool HTCanClick(const HTGate *gate, const HTProfile *shown, double now);
HTCommand HTDecide(const HTProfile *shown, const HTProfile *fresh);
void HTBegin(HTGate *gate, HTState before, double now);
bool HTObserve(HTGate *gate, HTState state, double now);
int HTFrame(double elapsed);
#endif

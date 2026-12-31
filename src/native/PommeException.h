// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#pragma once

#import <objc/message.h>
#include <stddef.h>
#include <stdint.h>

#if !defined(__arm64__) || !defined(__APPLE__)
#error Pomme native boundary currently supports Apple arm64 only.
#endif

#define POMME_EXPORT __attribute__((visibility("default")))

// No Objective-C object, autoreleased buffer or pointer into a catch frame escapes.
typedef struct {
    uint16_t *characters;
    size_t length;
} PommeString;

typedef struct {
    PommeString name;
    PommeString reason;
    PommeString stack;
} PommeError;

id pomme_hold(id thrown);
PommeError *pomme_capture_and_release(id owned);
extern PommeError pomme_foreign;
POMME_EXPORT void pomme_v1_free(PommeError *error);

// The status pointer is per invocation. A nested native-to-managed-to-native call
// cannot overwrite an outer error, and the success path needs neither TLS nor a pool.
// Keep the exception alive past objc_end_catch. If its last release ran there,
// a throwing dealloc could terminate inside libc++abi before another catch ran.
#define POMME_PROTECT(...)                              \
    id owned = nil;                                     \
    @try {                                              \
        __VA_ARGS__                                     \
        return NULL;                                    \
    } @catch (id thrown) {                              \
        owned = pomme_hold(thrown);                     \
    } @catch (...) {                                    \
        return &pomme_foreign;                          \
    }                                                   \
    return pomme_capture_and_release(owned)

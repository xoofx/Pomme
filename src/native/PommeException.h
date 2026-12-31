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

PommeError *pomme_capture(id thrown);
POMME_EXPORT void pomme_v1_free(PommeError *error);

// The status pointer is per invocation. A nested native-to-managed-to-native call
// cannot overwrite an outer error, and the success path needs neither TLS nor a pool.
#define POMME_CATCH @catch (id thrown) { return pomme_capture(thrown); }

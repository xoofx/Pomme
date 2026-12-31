// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#import "PommeException.h"
#import <Foundation/Foundation.h>
#include <stdlib.h>

// Non-null even when allocating the diagnostic failed. Never confuse failure with success.
static PommeError unavailable;
static uint16_t foreign_name[] = u"ForeignException";
PommeError pomme_foreign = { .name = { foreign_name, sizeof(foreign_name) / sizeof(uint16_t) - 1 } };

static void copy_string(PommeString *destination, NSString *value)
{
    NSUInteger length = value.length;
    if (!length || length > INT32_MAX) return;
    destination->characters = malloc(length * sizeof(unichar));
    if (!destination->characters) return;
    [value getCharacters:destination->characters range:NSMakeRange(0, length)];
    destination->length = length;
}

id pomme_hold(id thrown)
{
    @try { return [thrown retain]; }
    @catch (...) { return nil; }
}

PommeError *pomme_capture_and_release(id thrown)
{
    if (!thrown) return &unavailable;
    PommeError *error = calloc(1, sizeof(*error));

    // Formatting can itself raise, including from an NSException subclass.
    // Keep diagnostics already copied and never let this secondary exception escape.
    @try {
        @autoreleasepool {
            // Catch inside the pool so a throwing accessor still reaches pool pop.
            @try {
                if (error && [thrown isKindOfClass:[NSException class]]) {
                    NSException *exception = thrown;
                    copy_string(&error->name, exception.name);
                    copy_string(&error->reason, exception.reason);
                    copy_string(&error->stack, [exception.callStackSymbols componentsJoinedByString:@"\n"]);
                } else if (error) {
                    copy_string(&error->name, NSStringFromClass(object_getClass(thrown)));
                    copy_string(&error->reason, @"A non-NSException object was thrown.");
                }
            } @catch (...) {
                // Use the partial snapshot; do not message either object again.
            }
        }
    } @catch (...) {
        // A release performed while draining the diagnostic pool may itself raise.
    }
    @try { [thrown release]; }
    @catch (...) { /* Preserve the original diagnostics. Never retry a release. */ }
    return error ? error : &unavailable;
}

void pomme_v1_free(PommeError *error)
{
    if (!error || error == &unavailable || error == &pomme_foreign) return;
    free(error->name.characters);
    free(error->reason.characters);
    free(error->stack.characters);
    free(error);
}

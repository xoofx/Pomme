// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#import "PommeException.h"
#import <Foundation/Foundation.h>
#include <stdlib.h>

// Non-null even when allocating the diagnostic failed. Never confuse failure with success.
static PommeError unavailable;

static void copy_string(PommeString *destination, NSString *value)
{
    NSUInteger length = value.length;
    if (!length || length > INT32_MAX) return;
    destination->characters = malloc(length * sizeof(unichar));
    if (!destination->characters) return;
    [value getCharacters:destination->characters range:NSMakeRange(0, length)];
    destination->length = length;
}

PommeError *pomme_capture(id thrown)
{
    PommeError *error = calloc(1, sizeof(*error));
    if (!error) return &unavailable;

    // Formatting can itself raise, including from an NSException subclass.
    // Keep diagnostics already copied and never let this secondary exception escape.
    @try {
        @autoreleasepool {
            // Catch inside the pool so a throwing accessor still reaches pool pop.
            @try {
                if ([thrown isKindOfClass:[NSException class]]) {
                    NSException *exception = thrown;
                    copy_string(&error->name, exception.name);
                    copy_string(&error->reason, exception.reason);
                    copy_string(&error->stack, [exception.callStackSymbols componentsJoinedByString:@"\n"]);
                } else {
                    copy_string(&error->name, NSStringFromClass(object_getClass(thrown)));
                    copy_string(&error->reason, @"A non-NSException object was thrown.");
                }
            } @catch (id secondary) {
                // Use the partial snapshot; do not message either object again.
            }
        }
    } @catch (id poolFailure) {
        // A release performed while draining the diagnostic pool may itself raise.
    }
    return error;
}

void pomme_v1_free(PommeError *error)
{
    if (!error || error == &unavailable) return;
    free(error->name.characters);
    free(error->reason.characters);
    free(error->stack.characters);
    free(error);
}

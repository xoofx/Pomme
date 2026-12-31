// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

// Standalone native ownership test. No test hooks are exported by the shipping library.
#import "../src/native/PommeException.h"
#import <Foundation/Foundation.h>
#include <assert.h>

@interface PommeTestException : NSException
@end

static int destroyed;
@implementation PommeTestException
- (NSString *)reason { @throw [NSException exceptionWithName:@"Secondary" reason:@"bad accessor" userInfo:nil]; }
- (void)dealloc { ++destroyed; [super dealloc]; }
@end

static PommeError *raise_object(id exception)
{
    @try { @throw exception; }
    POMME_CATCH
}

int main(void)
{
    for (int i = 0; i < 1000; i++) {
        PommeError *error;
        @autoreleasepool {
            error = raise_object([PommeTestException exceptionWithName:@"Primary" reason:nil userInfo:nil]);
        }
        assert(error && error->name.length == 7 && !error->reason.length);
        pomme_v1_free(error);
    }
    assert(destroyed == 1000);

    PommeError *error;
    @autoreleasepool {
        error = raise_object([NSException exceptionWithName:@"Test" reason:@"abc\0def" userInfo:nil]);
    }
    assert(error->name.length == 4 && error->reason.length == 7);
    assert(error->reason.characters[3] == 0 && error->reason.characters[4] == 'd');
    pomme_v1_free(error);
    @autoreleasepool {
        error = raise_object(@"not an NSException");
        assert(error && error->reason.length);
        pomme_v1_free(error);
    }
}

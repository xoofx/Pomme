// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

// Test-only receivers. Use real Objective-C methods, not invalid addresses, to
// force an exception from each return convention and the custom RR slow paths.
#import <Foundation/Foundation.h>

static void fail(SEL selector) __attribute__((noreturn));
static void fail(SEL selector)
{
    @throw [NSException exceptionWithName:@"PommeFixtureException"
                                   reason:NSStringFromSelector(selector)
                                 userInfo:nil];
}

extern void fixture_throw_foreign(void) __attribute__((noreturn));

@interface PommeExceptionFixture : NSObject
@end

@implementation PommeExceptionFixture
- (double)doubleValue { fail(_cmd); }
- (int)intValue { fixture_throw_foreign(); }
- (float)floatValue { fail(_cmd); }
- (NSRect)rectValue { fail(_cmd); }
- (NSOperatingSystemVersion)operatingSystemVersion { fail(_cmd); }
- (id)retain { fail(_cmd); }
- (oneway void)release { fail(_cmd); }
- (id)autorelease { fail(_cmd); }
- (void)destroyFixture { [super release]; }
@end

// Any failure during setup/cleanup must terminate the child rather than unwind
// through the test harness. Only the calls under test may raise across a bridge.
void *fixture_create(void)
{
    @try { return [PommeExceptionFixture new]; }
    @catch (id unexpected) { abort(); }
}

void fixture_destroy(PommeExceptionFixture *object)
{
    @try { [object destroyFixture]; }
    @catch (id unexpected) { abort(); }
}

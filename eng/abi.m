// Compile-only reference for BindingTests and MetalLayoutTests. Not linked into Pomme.
#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#include <stddef.h>

#define CHECK_SIZE(T, n) _Static_assert(sizeof(T) == n, #T " size changed")
CHECK_SIZE(NSRange, 16);
CHECK_SIZE(NSFastEnumerationState, 64);
CHECK_SIZE(CGRect, 32);
CHECK_SIZE(MTLRegion, 48);
CHECK_SIZE(MTLPackedFloat3, 12);
CHECK_SIZE(MTLPackedFloat4x3, 48);
CHECK_SIZE(MTLComponentTransform, 64);
CHECK_SIZE(MTLDispatchThreadsIndirectArguments, 24);
CHECK_SIZE(MTLAccelerationStructureInstanceDescriptor, 64);
_Static_assert(offsetof(NSRange, length) == 8, "NSRange.length");
_Static_assert(offsetof(MTLRegion, size) == 24, "MTLRegion.size");
_Static_assert(offsetof(MTLAccelerationStructureInstanceDescriptor, options) == 48, "instance options");

// Compile-only reference for BindingTests, FoundationCallbackTests and MetalLayoutTests. Not linked into Pomme.
#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#import <CoreAudioTypes/CoreAudioTypes.h>
#import <CoreVideo/CoreVideo.h>
#import <CoreGraphics/CoreGraphics.h>
#include <stddef.h>

#define CHECK_SIZE(T, n) _Static_assert(sizeof(T) == n, #T " size changed")
CHECK_SIZE(id, 8);
CHECK_SIZE(CVBufferRef, 8);
CHECK_SIZE(CGColorSpaceRef, 8);
_Static_assert(_Generic(kCVImageBufferCleanApertureKey, CFStringRef: 1, default: 0), "Clean aperture key");
_Static_assert(_Generic(kCVImageBufferYCbCrMatrix_ITU_R_709_2, CFStringRef: 1, default: 0), "YCbCr value");
CHECK_SIZE(NSUInteger, 8);
CHECK_SIZE(BOOL, 1);
CHECK_SIZE(BOOL *, 8);
CHECK_SIZE(AudioStreamBasicDescription, 40);
CHECK_SIZE(NSRange, 16);
CHECK_SIZE(NSFastEnumerationState, 64);
CHECK_SIZE(CGRect, 32);
CHECK_SIZE(MTLRegion, 48);
CHECK_SIZE(MTLPackedFloat3, 12);
CHECK_SIZE(MTLPackedFloat4x3, 48);
CHECK_SIZE(MTLComponentTransform, 64);
CHECK_SIZE(MTLDispatchThreadsIndirectArguments, 24);
CHECK_SIZE(MTLAccelerationStructureInstanceDescriptor, 64);
_Static_assert(_Alignof(BOOL) == 1, "BOOL alignment changed");
_Static_assert(_Generic((BOOL)0, _Bool: 1, default: 0), "BOOL must be _Bool (ObjC encoding 'B')");
_Static_assert(_Generic((NSUInteger)0, unsigned long: 1, default: 0), "NSUInteger must be unsigned long (ObjC encoding 'Q')");
_Static_assert(offsetof(NSRange, length) == 8, "NSRange.length");
_Static_assert(offsetof(MTLRegion, size) == 24, "MTLRegion.size");
_Static_assert(offsetof(MTLAccelerationStructureInstanceDescriptor, options) == 48, "instance options");

typedef void (^PommeArrayEnumerationBlock)(id obj, NSUInteger idx, BOOL *stop);
typedef void (^PommeNotificationBlock)(NSNotification *notification);

__attribute__((unused))
static void pomme_check_foundation_block_signatures(
    NSArray *array,
    NSIndexSet *indexes,
    NSEnumerationOptions options,
    NSNotificationCenter *center,
    NSNotificationName name,
    id object,
    NSOperationQueue *queue,
    PommeArrayEnumerationBlock enumerateBlock,
    PommeNotificationBlock notificationBlock)
{
    [array enumerateObjectsUsingBlock:enumerateBlock];
    [array enumerateObjectsWithOptions:options usingBlock:enumerateBlock];
    [array enumerateObjectsAtIndexes:indexes options:options usingBlock:enumerateBlock];
    (void)[center addObserverForName:name object:object queue:queue usingBlock:notificationBlock];
}

#import <Foundation/Foundation.h>
#import <Security/Security.h>

static NSMutableDictionary *queryFor(const char *key)
{
    return [@{(id)kSecClass: (id)kSecClassGenericPassword,
              (id)kSecAttrService: @"VaticanDefendor",
              (id)kSecAttrAccount: [NSString stringWithUTF8String:key]} mutableCopy];
}

extern "C" int VDReadRefresh(const char *key, unsigned char *data, int capacity)
{
    NSMutableDictionary *query = queryFor(key);
    query[(id)kSecReturnData] = @YES;
    CFTypeRef result = NULL;
    OSStatus status = SecItemCopyMatching((__bridge CFDictionaryRef)query, &result);
    if (status == errSecItemNotFound) return 0;
    if (status != errSecSuccess) return -1;
    NSData *value = CFBridgingRelease(result);
    if (value.length > capacity) return -1;
    [value getBytes:data length:value.length];
    return (int)value.length;
}

extern "C" int VDWriteRefresh(const char *key, const char *token)
{
    NSMutableDictionary *query = queryFor(key);
    if (!token)
    {
        OSStatus status = SecItemDelete((__bridge CFDictionaryRef)query);
        return status == errSecItemNotFound ? errSecSuccess : status;
    }
    NSDictionary *attributes = @{(id)kSecValueData: [NSData dataWithBytes:token length:strlen(token)],
                                 (id)kSecAttrAccessible: (id)kSecAttrAccessibleWhenUnlockedThisDeviceOnly};
    OSStatus status = SecItemUpdate((__bridge CFDictionaryRef)query, (__bridge CFDictionaryRef)attributes);
    if (status != errSecItemNotFound) return status;
    [query addEntriesFromDictionary:attributes];
    return SecItemAdd((__bridge CFDictionaryRef)query, NULL);
}

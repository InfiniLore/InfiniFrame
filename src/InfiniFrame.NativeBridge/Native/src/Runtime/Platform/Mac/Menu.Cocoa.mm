// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <cstring>
#include <string>
#include <unordered_map>

#include <Cocoa/Cocoa.h>

#include "Runtime/Platform/Mac/Window.Cocoa.Internal.h"
// ---------------------------------------------------------------------------------------------------------------------
// MenuActionHandler – target-action helper
// ---------------------------------------------------------------------------------------------------------------------
@interface MenuActionHandler : NSObject
@property (nonatomic, assign) InfiniFrameWindow* window;
@property (nonatomic, assign) std::unordered_map<NSInteger, std::string>* tagToItemId;
- (void)menuItemClicked:(NSMenuItem*)sender;
@end

@implementation MenuActionHandler

- (void)menuItemClicked:(NSMenuItem*)sender {
    if (_window == nullptr || _tagToItemId == nullptr)
        return;

    NSInteger tag = [sender tag];
    auto it = _tagToItemId->find(tag);
    if (it == _tagToItemId->end())
        return;

    std::string message = std::string("menu:") + it->second;
    _window->SendWebMessage(message.c_str());
}

@end
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
namespace {
    void BuildMenuFromJson(
        NSMenu* parentMenu,
        NSArray* items,
        std::unordered_map<std::string, NSInteger>& idToTag,
        std::unordered_map<NSInteger, std::string>& tagToId,
        NSInteger& nextTag,
        MenuActionHandler* handler
    ) {
        for (id item in items) {
            if (![item isKindOfClass:[NSDictionary class]])
                continue;

            NSDictionary* obj = (NSDictionary*)item;
            id identifier = [obj objectForKey:@"id"];
            if (![identifier isKindOfClass:[NSString class]])
                continue;

            std::string itemId([(NSString*)identifier UTF8String]);
            id typeValue = [obj objectForKey:@"type"];
            const int64_t type = [typeValue isKindOfClass:[NSNumber class]]
                ? [(NSNumber*)typeValue longLongValue]
                : 0;
            id enabledValue = [obj objectForKey:@"isEnabled"];
            const bool isEnabled = [enabledValue isKindOfClass:[NSNumber class]]
                ? [(NSNumber*)enabledValue boolValue]
                : true;
            id visibleValue = [obj objectForKey:@"isVisible"];
            const bool isVisible = [visibleValue isKindOfClass:[NSNumber class]]
                ? [(NSNumber*)visibleValue boolValue]
                : true;
            if (!isVisible)
                continue;

            if (type == 1) {
                [parentMenu addItem:[NSMenuItem separatorItem]];
                continue;
            }

            id labelValue = [obj objectForKey:@"label"];
            NSString* label = [labelValue isKindOfClass:[NSString class]]
                ? (NSString*)labelValue
                : @"";

            NSInteger tag = nextTag++;
            idToTag[itemId] = tag;
            tagToId[tag] = itemId;

            NSMenuItem* menuItem = [[NSMenuItem alloc]
                initWithTitle:label
                action:@selector(menuItemClicked:)
                keyEquivalent:@""];
            [menuItem setTag:tag];
            [menuItem setTarget:handler];
            [menuItem setEnabled:isEnabled ? YES : NO];

            if (type == 2) {
                NSMenu* subMenu = [[NSMenu alloc] initWithTitle:label];
                id childrenValue = [obj objectForKey:@"children"];
                if ([childrenValue isKindOfClass:[NSArray class]]) {
                    NSArray* children = (NSArray*)childrenValue;
                    BuildMenuFromJson(subMenu, children, idToTag, tagToId, nextTag, handler);
                }
                [menuItem setSubmenu:subMenu];
                [subMenu release];
            }

            [parentMenu addItem:menuItem];
            [menuItem release];
        }
    }
}
// ---------------------------------------------------------------------------------------------------------------------
// InfiniFrameWindow menu methods
// ---------------------------------------------------------------------------------------------------------------------
void InfiniFrameWindow::ApplyInitMenuBar(const char* menuBarJson) {
    if (menuBarJson == nullptr || menuBarJson[0] == '\0')
        return;

    if (m_impl->_menuBar != nil) {
        [NSApp setMainMenu:nil];
        [m_impl->_menuBar release];
        m_impl->_menuBar = nil;
        m_impl->_menuItemIdToTag.clear();
        m_impl->_menuTagToItemId.clear();
        m_impl->_nextMenuTag = 1;
    }

    if (m_impl->_menuActionHandler == nil) {
        m_impl->_menuActionHandler = [[MenuActionHandler alloc] init];
        [m_impl->_menuActionHandler setWindow:this];
        [m_impl->_menuActionHandler setTagToItemId:&m_impl->_menuTagToItemId];
    }

    // This Cocoa-only configuration is consumed as Foundation objects, so parse it
    // directly into those types instead of routing it through the SIMD DOM parser.
    NSData* jsonData = [[NSData alloc]
        initWithBytes:menuBarJson
        length:std::strlen(menuBarJson)];
    id jsonRoot = [NSJSONSerialization JSONObjectWithData:jsonData options:0 error:nil];
    [jsonData release];
    if (![jsonRoot isKindOfClass:[NSDictionary class]])
        return;

    id itemsValue = [(NSDictionary*)jsonRoot objectForKey:@"items"];
    if (![itemsValue isKindOfClass:[NSArray class]])
        return;

    NSMenu* menuBar = [[NSMenu alloc] initWithTitle:@"MainMenu"];
    BuildMenuFromJson(
        menuBar, (NSArray*)itemsValue,
        m_impl->_menuItemIdToTag,
        m_impl->_menuTagToItemId,
        m_impl->_nextMenuTag,
        m_impl->_menuActionHandler
    );

    m_impl->_menuBar = menuBar;
    m_impl->_menuBarJson = [[NSString stringWithUTF8String:menuBarJson] retain];

    [NSApp setMainMenu:menuBar];
}

void InfiniFrameWindow::SetMenuBarJson(const char* menuBarJson) {
    ApplyInitMenuBar(menuBarJson);
}

void InfiniFrameWindow::SetMenuItemEnabledById(const char* menuItemId, bool enabled) {
    auto it = m_impl->_menuItemIdToTag.find(menuItemId);
    if (it == m_impl->_menuItemIdToTag.end())
        return;

    NSInteger tag = it->second;
    NSMenu* menuBar = [NSApp mainMenu];
    if (menuBar == nil)
        return;

    NSArray* items = [menuBar itemArray];
    for (NSMenuItem* topItem in items) {
        NSMenu* subMenu = [topItem submenu];
        if (subMenu == nil) continue;

        NSMenuItem* found = [subMenu itemWithTag:tag];
        if (found != nil) {
            [found setEnabled:enabled ? YES : NO];
            return;
        }

        NSArray* subItems = [subMenu itemArray];
        for (NSMenuItem* subItem in subItems) {
            NSMenu* nestedMenu = [subItem submenu];
            if (nestedMenu == nil) continue;

            NSMenuItem* nestedFound = [nestedMenu itemWithTag:tag];
            if (nestedFound != nil) {
                [nestedFound setEnabled:enabled ? YES : NO];
                return;
            }
        }
    }
}

void InfiniFrameWindow::SetMenuItemVisibleById(const char* menuItemId, bool visible) {
    auto it = m_impl->_menuItemIdToTag.find(menuItemId);
    if (it == m_impl->_menuItemIdToTag.end())
        return;

    NSInteger tag = it->second;
    NSMenu* menuBar = [NSApp mainMenu];
    if (menuBar == nil)
        return;

    NSArray* items = [menuBar itemArray];
    for (NSMenuItem* topItem in items) {
        NSMenu* subMenu = [topItem submenu];
        if (subMenu == nil) continue;

        NSMenuItem* found = [subMenu itemWithTag:tag];
        if (found != nil) {
            [found setHidden:visible ? NO : YES];
            return;
        }

        NSArray* subItems = [subMenu itemArray];
        for (NSMenuItem* subItem in subItems) {
            NSMenu* nestedMenu = [subItem submenu];
            if (nestedMenu == nil) continue;

            NSMenuItem* nestedFound = [nestedMenu itemWithTag:tag];
            if (nestedFound != nil) {
                [nestedFound setHidden:visible ? NO : YES];
                return;
            }
        }
    }
}

void InfiniFrameWindow::ClickMenuItemById(const char* menuItemId) {
    if (m_impl->common._webMessageReceivedCallback == nullptr)
        return;

    std::string message = std::string("menu:") + menuItemId;
    SendWebMessage(message.c_str());
}

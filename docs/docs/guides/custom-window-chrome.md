# Custom Window Chrome Guide

InfiniFrame uses the operating system's title bar and resize handles by default.
Keep the defaults if your application only needs standard window controls.
To draw your own title bar, enable [chromeless mode](decorations-feature.md) and supply the controls in your application.

## Enable Chromeless Mode

```csharp
builder.WithWindow(window => window.SetChromeless());
```

On Windows, call `SetResizable(true)` after `SetChromeless()` if your window needs resizing.

## Blazor window controls

In a [Blazor WebView](blazor-webview.md), inject the window into your Razor layout.
Use ordinary buttons so the controls are also accessible from the keyboard.

```razor
@using InfiniFrame
@inject IInfiniFrameWindow Window

<header>
    <button type="button" @onclick="() => Window.SetMinimized()">Minimize</button>
    <button type="button" @onclick="() => Window.ToggleMaximized()">Maximize or restore</button>
    <button type="button" @onclick="() => Window.Close()">Close</button>
</header>
```

For custom drag and resize handles, see the [data attributes](#data-attribute-convention) below.
If you handle pointer events in Razor, [IInfiniFrameJs](javascript-interop.md#iinfiniframejs)
provides pointer capture and release. The application supplies the markup and styles.

## JavaScript Window Chrome API

Use `window.infiniframe.windowChrome` to bind controls to elements in your page.

### API: `window.infiniframe.windowChrome.register()`

```typescript
window.infiniframe.windowChrome.register({
    dragRegion: '.app-titlebar',           // CSS selector for drag area
    controls: {
        minimize: '[data-role=minimize]',    // CSS selector for minimize button
        maximize: '[data-role=maximize]',    // CSS selector for maximize button
        close: '[data-role=close]'           // CSS selector for close button
    },
    resize: {
        top: '.resize-top',                  // Optional: CSS selectors for resize zones
        right: '.resize-right',
        bottom: '.resize-bottom',
        left: '.resize-left',
        topLeft: '.resize-top-left',
        topRight: '.resize-top-right',
        bottomLeft: '.resize-bottom-left',
        bottomRight: '.resize-bottom-right'
    }
});
```

**Drag regions:**
- Pointer-down starts window drag (with pointer capture for stable tracking)
- Double-click toggles maximize/restore
- Dragging from a maximized state restores the window and centers it under the cursor

**Window controls:**
- Minimize, maximize/restore, and close use the native window management APIs
- Click events are handled automatically

**Resize zones:**
- Pointer-drag on edges/corners resizes the window
- Works with all 8 directions (4 edges + 4 corners)
- Hide your resize handles while the window is maximized.

### Data Attribute Convention

Add attributes to your markup and call `window.infiniframe.windowChrome.register({})`
once the InfiniFrame bridge is available. You can also pass selectors in the same call.

```html
<!-- Drag region -->
<div data-infiniframe-drag-region>
    <span>My Application</span>
</div>

<!-- Window control buttons -->
<button data-infiniframe-window-action="minimize">Minimize</button>
<button data-infiniframe-window-action="maximize">Maximize</button>
<button data-infiniframe-window-action="close">Close</button>

<!-- Resize zones -->
<div data-infiniframe-resize="top"></div>
<div data-infiniframe-resize="right"></div>
<div data-infiniframe-resize="bottom"></div>
<div data-infiniframe-resize="left"></div>
<div data-infiniframe-resize="top-left"></div>
<div data-infiniframe-resize="top-right"></div>
<div data-infiniframe-resize="bottom-left"></div>
<div data-infiniframe-resize="bottom-right"></div>
```

Give each resize zone a visible hit area with CSS. Use separate elements for the drag region and the buttons.

### Plain HTML Example

```html
<!DOCTYPE html>
<html>
<head>
    <style>
        .app-titlebar {
            display: flex;
            align-items: center;
            height: 32px;
            background: #1e1e2e;
            user-select: none;
        }
        .app-titlebar span { flex: 1; padding: 0 12px; color: #fff; }
        .window-buttons { display: flex; height: 100%; }
        .window-buttons button {
            width: 46px; height: 100%; border: none;
            background: transparent; color: #fff; cursor: pointer;
            font-size: 14px;
        }
        .window-buttons button:hover { background: rgba(255,255,255,0.1); }
        .resize-top { position: absolute; top: 0; left: 0; right: 0; height: 5px; cursor: n-resize; }
        .resize-right { position: absolute; top: 0; right: 0; bottom: 0; width: 5px; cursor: e-resize; }
        .resize-bottom { position: absolute; bottom: 0; left: 0; right: 0; height: 5px; cursor: s-resize; }
        .resize-left { position: absolute; top: 0; left: 0; bottom: 0; width: 5px; cursor: w-resize; }
    </style>
</head>
<body>
    <div class="app-titlebar">
        <span>My Application</span>
        <div class="window-buttons">
            <button data-role="minimize">&#x1F5D5;</button>
            <button data-role="maximize">&#x1F5D6;</button>
            <button data-role="close">&#x2715;</button>
        </div>
    </div>
    <main>Content here</main>
    <div class="resize-top"></div>
    <div class="resize-right"></div>
    <div class="resize-bottom"></div>
    <div class="resize-left"></div>

    <script>
        window.infiniframe.windowChrome.register({
            dragRegion: '.app-titlebar',
            controls: {
                minimize: '[data-role=minimize]',
                maximize: '[data-role=maximize]',
                close: '[data-role=close]'
            },
            resize: {
                top: '.resize-top',
                right: '.resize-right',
                bottom: '.resize-bottom',
                left: '.resize-left'
            }
        });
    </script>
</body>
</html>
```

### React Example

```tsx
import { useEffect, useRef } from 'react';

function TitleBar() {
    const titleRef = useRef<HTMLDivElement>(null);

    useEffect(() => {
        // Register after mount
        window.infiniframe?.windowChrome?.register({
            dragRegion: '.app-titlebar',
            controls: {
                minimize: '[data-role=minimize]',
                maximize: '[data-role=maximize]',
                close: '[data-role=close]'
            },
            resize: {
                top: '.resize-top',
                right: '.resize-right',
                bottom: '.resize-bottom',
                left: '.resize-left'
            }
        });

        return () => {
            window.infiniframe?.windowChrome?.unregister();
        };
    }, []);

    return (
        <>
            <div className="app-titlebar" ref={titleRef}>
                <span>My React App</span>
                <div className="window-buttons">
                    <button data-role="minimize">&#x1F5D5;</button>
                    <button data-role="maximize">&#x1F5D6;</button>
                    <button data-role="close">&#x2715;</button>
                </div>
            </div>
            <div className="resize-top" />
            <div className="resize-right" />
            <div className="resize-bottom" />
            <div className="resize-left" />
        </>
    );
}
```

### Vue Example

```vue
<template>
    <div class="app-titlebar">
        <span>My Vue App</span>
        <div class="window-buttons">
            <button data-role="minimize">&#x1F5D5;</button>
            <button data-role="maximize">&#x1F5D6;</button>
            <button data-role="close">&#x2715;</button>
        </div>
    </div>
    <div class="resize-top" />
    <div class="resize-right" />
    <div class="resize-bottom" />
    <div class="resize-left" />
</template>

<script setup>
import { onMounted, onUnmounted } from 'vue';

onMounted(() => {
    window.infiniframe?.windowChrome?.register({
        dragRegion: '.app-titlebar',
        controls: {
            minimize: '[data-role=minimize]',
            maximize: '[data-role=maximize]',
            close: '[data-role=close]'
        },
        resize: {
            top: '.resize-top',
            right: '.resize-right',
            bottom: '.resize-bottom',
            left: '.resize-left'
        }
    });
});

onUnmounted(() => {
    window.infiniframe?.windowChrome?.unregister();
});
</script>
```

### Unregistering

Call `unregister()` to remove all event listeners and clean up:

```typescript
window.infiniframe.windowChrome.unregister();
```

## See Also

- [Decorations Feature](decorations-feature.md) Chromeless mode and transparency settings
- [Window Features Architecture](window-features-architecture.md) How the feature system works
- [Core Window Guide](core-window.md) Builder API and feature overview

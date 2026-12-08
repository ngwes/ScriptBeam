// The code blocks (Expressive Code), in ScriptBeam's colours. Starlight loads this file by itself;
// the syntax colours are in src/code-themes.mjs, the frame colours in src/styles/scriptbeam.css.
import { defineEcConfig } from '@astrojs/starlight/expressive-code';
import { scriptBeamDark, scriptBeamLight } from './src/code-themes.mjs';

export default defineEcConfig({
	// Dark first, as on the rest of the site; Starlight's theme switch selects one of the two
	themes: [scriptBeamDark, scriptBeamLight],
	styleOverrides: {
		borderRadius: 'var(--sb-radius)',
		borderWidth: '1px',
		borderColor: 'var(--sb-code-frame)',
		codeFontFamily: 'var(--__sl-font-mono)',
		codeFontSize: '0.875rem',
		codeLineHeight: '1.7',
		uiFontFamily: 'var(--__sl-font)',
		uiFontSize: 'var(--sl-text-xs)',
		uiFontWeight: '600',
		focusBorder: 'var(--sl-color-accent)',
		scrollbarThumbColor: 'var(--sb-code-frame)',
		scrollbarThumbHoverColor: 'var(--sl-color-accent)',
		frames: {
			frameBoxShadowCssValue: 'none',
			editorTabBarBackground: 'var(--sb-code-header)',
			editorTabBarBorderColor: 'var(--sb-code-frame)',
			editorTabBarBorderBottomColor: 'var(--sb-code-frame)',
			editorActiveTabBackground: 'var(--sb-code-bg)',
			editorActiveTabForeground: 'var(--sl-color-white)',
			editorActiveTabBorderColor: 'transparent',
			// The open tab is lit from above by the beam
			editorActiveTabIndicatorTopColor: 'var(--sb-beam)',
			editorActiveTabIndicatorBottomColor: 'transparent',
			editorActiveTabIndicatorHeight: '2px',
			terminalTitlebarBackground: 'var(--sb-code-header)',
			terminalTitlebarForeground: 'var(--sl-color-gray-3)',
			terminalTitlebarBorderBottomColor: 'var(--sb-code-frame)',
			terminalTitlebarDotsForeground: 'var(--sl-color-gray-4)',
			terminalTitlebarDotsOpacity: '0.6',
			inlineButtonForeground: 'var(--sl-color-gray-2)',
			inlineButtonBackground: 'var(--sl-color-gray-5)',
			inlineButtonBorder: 'var(--sl-color-hairline-light)',
			tooltipSuccessBackground: 'var(--sl-color-bg-accent)',
			tooltipSuccessForeground: 'var(--sl-color-text-invert)',
		},
	},
});

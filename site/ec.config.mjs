// Settings for Expressive Code, the engine behind the code blocks; Starlight picks this file up
// without being pointed at it. Token colours live in src/code-themes.mjs; the frame colours below
// refer to custom properties of src/styles/scriptbeam.css, so they follow the theme switch.
import { defineEcConfig } from '@astrojs/starlight/expressive-code';
import { scriptBeamDark, scriptBeamLight } from './src/code-themes.mjs';

export default defineEcConfig({
	// Night variant listed first because night is the site default; the other one serves the light theme
	themes: [scriptBeamDark, scriptBeamLight],
	styleOverrides: {
		borderRadius: 'var(--beam-round)',
		borderWidth: '1px',
		borderColor: 'var(--beam-code-edge)',
		codeFontFamily: 'var(--__sl-font-mono)',
		codeFontSize: '0.875rem',
		codeLineHeight: '1.7',
		uiFontFamily: 'var(--__sl-font)',
		uiFontSize: 'var(--sl-text-xs)',
		uiFontWeight: '600',
		focusBorder: 'var(--sl-color-accent)',
		scrollbarThumbColor: 'var(--beam-code-edge)',
		scrollbarThumbHoverColor: 'var(--sl-color-accent)',
		frames: {
			frameBoxShadowCssValue: 'none',
			editorTabBarBackground: 'var(--beam-code-titlebar)',
			editorTabBarBorderColor: 'var(--beam-code-edge)',
			editorTabBarBorderBottomColor: 'var(--beam-code-edge)',
			editorActiveTabBackground: 'var(--beam-code-ground)',
			editorActiveTabForeground: 'var(--sl-color-white)',
			editorActiveTabBorderColor: 'transparent',
			// A file name tab carries a 2px line of cyan along its top edge
			editorActiveTabIndicatorTopColor: 'var(--beam-ray)',
			editorActiveTabIndicatorBottomColor: 'transparent',
			editorActiveTabIndicatorHeight: '2px',
			terminalTitlebarBackground: 'var(--beam-code-titlebar)',
			terminalTitlebarForeground: 'var(--sl-color-gray-3)',
			terminalTitlebarBorderBottomColor: 'var(--beam-code-edge)',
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

// Token colours of ScriptBeam's code blocks, one set per theme.
//
// C# keywords take the beam's cyan and string literals the amber; type names are a cool blue,
// numbers and other constants a soft violet. Method names are the brightest ink and comments step
// back in muted italics. Measured against each block's ground, no colour falls below 5:1, and on a
// marked line none falls below 4.5:1.
import { ExpressiveCodeTheme } from '@astrojs/starlight/expressive-code';

const theme = ({ name, type, bg, fg, c }) =>
	new ExpressiveCodeTheme({
		name,
		type,
		colors: {
			'editor.background': bg,
			'editor.foreground': fg,
			'editor.selectionBackground': c.selection,
			'editorLineNumber.foreground': c.comment,
		},
		tokenColors: [
			{ settings: { foreground: fg } },
			{
				scope: ['comment', 'punctuation.definition.comment', 'comment.block.documentation'],
				settings: { foreground: c.comment, fontStyle: 'italic' },
			},
			{
				scope: [
					'string',
					'string.quoted',
					'string.interpolated',
					'punctuation.definition.string',
					'constant.character.escape',
					'markup.inline.raw',
				],
				settings: { foreground: c.string },
			},
			{
				scope: [
					'keyword',
					'keyword.control',
					'keyword.other',
					'keyword.operator.new',
					'keyword.operator.expression',
					'storage',
					'storage.type',
					'storage.modifier',
				],
				settings: { foreground: c.keyword },
			},
			{
				scope: [
					'entity.name.type',
					'entity.name.class',
					'entity.name.interface',
					'entity.name.struct',
					'entity.name.namespace',
					'support.type',
					'support.class',
					'storage.type.cs',
					'keyword.type',
				],
				settings: { foreground: c.type },
			},
			{
				scope: ['constant', 'constant.numeric', 'constant.language', 'support.constant', 'variable.other.constant'],
				settings: { foreground: c.constant },
			},
			{
				scope: ['entity.name.function', 'support.function', 'meta.function-call entity.name.function'],
				settings: { foreground: c.func },
			},
			{
				scope: [
					'variable.other.property',
					'variable.other.object.property',
					'entity.name.variable.property',
					'support.type.property-name',
					'meta.object-literal.key',
					'entity.name.tag',
					'entity.other.attribute-name',
				],
				settings: { foreground: c.property },
			},
			{ scope: ['punctuation', 'meta.brace', 'keyword.operator'], settings: { foreground: c.punctuation } },
			{ scope: ['variable', 'variable.parameter', 'variable.other.readwrite'], settings: { foreground: fg } },
			{ scope: ['markup.heading', 'entity.name.section'], settings: { foreground: c.keyword, fontStyle: 'bold' } },
			{ scope: ['markup.bold'], settings: { fontStyle: 'bold' } },
			{ scope: ['markup.italic'], settings: { fontStyle: 'italic' } },
			{ scope: ['markup.underline.link', 'string.other.link'], settings: { foreground: c.keyword, fontStyle: 'underline' } },
			{ scope: ['markup.inserted'], settings: { foreground: c.inserted } },
			{ scope: ['markup.deleted'], settings: { foreground: c.deleted } },
		],
	});

// Night variant; bg equals --beam-code-ground of the dark palette
export const scriptBeamDark = theme({
	name: 'scriptbeam-dark',
	type: 'dark',
	bg: '#0e1629',
	fg: '#d3dbe8',
	c: {
		comment: '#8592ad',
		keyword: '#5ad9ec',
		string: '#f2c47a',
		type: '#8ab4ff',
		constant: '#c9adff',
		func: '#eef3fb',
		property: '#a9d4ff',
		punctuation: '#a3afc8',
		inserted: '#6fe0a4',
		deleted: '#ff8f85',
		selection: '#1d3350',
	},
});

// Paper variant; bg equals --beam-code-ground of the light palette
export const scriptBeamLight = theme({
	name: 'scriptbeam-light',
	type: 'light',
	bg: '#eef3f9',
	fg: '#1f2a3d',
	c: {
		comment: '#596682',
		keyword: '#00697a',
		string: '#8a4f00',
		type: '#2453b0',
		constant: '#6a3dbd',
		func: '#0a1120',
		property: '#1b5a99',
		punctuation: '#4a566e',
		inserted: '#17734a',
		deleted: '#b3261e',
		selection: '#cfe3f0',
	},
});

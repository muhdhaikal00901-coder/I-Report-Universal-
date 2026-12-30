/** @type {import('tailwindcss').Config} */
// ============================================================================
// Tailwind config for I-REPORT.
//   Build : cd .config  ->  npm install (once)  ->  npm run css:build
//   Watch : npm run css:watch   (rebuilds on every save while you work)
//   Output: ../wwwroot/css/site.css  (linked by Pages/Shared/_Layout.cshtml)
//
// Tailwind only puts a class in site.css if it can SEE it in one of the files
// below, so every place that writes class names is listed - including C#
// (Helpers / Models build badge and card classes) and the JS modules that
// render HTML at runtime.
// ============================================================================
module.exports = {
    content: [
        '../Pages/**/*.{cshtml,cs}',
        '../Helpers/**/*.cs',
        '../Models/**/*.cs',
        '../Services/**/*.cs',
        '../wwwroot/js/**/*.js',
    ],
    // Status / tone colours that are built from parts at runtime
    // (e.g. "bg-" + tone + "-700"), so they never appear whole in a file.
    safelist: [
        { pattern: /^(bg|text)-(amber|emerald|orange|rose|sky|teal|violet)-(700|800)$/, variants: ['hover'] },
        'shadow',
        'sm:block',
    ],
    theme: {
        extend: {},
    },
    plugins: [],
};

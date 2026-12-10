const fs = require('fs');
const path = require('path');

const dir = __dirname;
const files = fs.readdirSync(dir);

let modifiedCount = 0;

for (const file of files) {
  if (!file.endsWith('Select.tsx') || file === 'InfiniteScrollSelect.tsx') {
    continue;
  }

  const filePath = path.join(dir, file);
  let content = fs.readFileSync(filePath, 'utf-8');
  let originalContent = content;

  // Replace dummySelectedItem with defaultSelectedItem
  content = content.replace(/dummySelectedItem/g, 'defaultSelectedItem');

  // Replace SelectedItem?: with defaultSelectedItem?:
  content = content.replace(/SelectedItem\?:/g, 'defaultSelectedItem?:');

  // Replace destructuring SelectedItem, with defaultSelectedItem,
  // We need to be careful not to replace SelectedItem={SelectedItem} yet
  const destructureRegex = /(const\s+\w+Select(?:[\s\S]*?)?=\s*\(\{\s*)([\s\S]*?)(\}\)\s*=>\s*{)/;
  content = content.replace(destructureRegex, (match, start, inner, end) => {
    return start + inner.replace(/\bSelectedItem\b/, 'defaultSelectedItem') + end;
  });

  // Replace SelectedItem={SelectedItem} with SelectedItem={defaultSelectedItem}
  content = content.replace(/SelectedItem=\{SelectedItem\}/g, 'SelectedItem={defaultSelectedItem}');

  // Fix IdentityTypeSelect.tsx and ProcesoSelect.tsx
  if (file === 'IdentityTypeSelect.tsx' || file === 'ProcesoSelect.tsx') {
    if (!content.includes('defaultSelectedItem')) {
      content = content.replace(/interface SelectProps {/, 'interface SelectProps {\n  defaultSelectedItem?: any;');
      content = content.replace(/isLoading = false,/, 'isLoading = false,\n  defaultSelectedItem,');
      content = content.replace(/(<InfiniteScrollSelect[\s\S]*?)(\/?>)/, (match, prefix, suffix) => {
        return prefix + '  SelectedItem={defaultSelectedItem}\n    ' + suffix;
      });
    }
  }

  if (content !== originalContent) {
    fs.writeFileSync(filePath, content, 'utf-8');
    modifiedCount++;
    console.log(`Updated ${file}`);
  }
}

console.log(`Modified ${modifiedCount} files.`);

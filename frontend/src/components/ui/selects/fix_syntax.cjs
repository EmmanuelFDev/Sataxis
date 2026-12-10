const fs = require('fs');
const path = require('path');

const dir = __dirname;
const files = fs.readdirSync(dir);

for (const file of files) {
  if (!file.endsWith('.tsx')) continue;

  let filePath = path.join(dir, file);
  let content = fs.readFileSync(filePath, 'utf-8');
  let original = content;

  // Fix isLoading,, -> isLoading,
  content = content.replace(/isLoading,,\s*defaultSelectedItem/g, 'isLoading,\n  defaultSelectedItem');

  // Fix IdentityTypeSelect and ProcesoSelect generic type issue
  if (file === 'IdentityTypeSelect.tsx' || file === 'ProcesoSelect.tsx') {
    content = content.replace(/<InfiniteScrollSelect<([\w]+)\s+SelectedItem=\{defaultSelectedItem\}\s*>\n\s*endpoint/g, '<InfiniteScrollSelect<$1>\n      SelectedItem={defaultSelectedItem}\n      endpoint');
    content = content.replace(/<InfiniteScrollSelect<([\w]+)\s+SelectedItem=\{defaultSelectedItem\}\s*>\n\s*>/g, '<InfiniteScrollSelect<$1>\n      SelectedItem={defaultSelectedItem}');
  }

  if (content !== original) {
    fs.writeFileSync(filePath, content, 'utf-8');
    console.log('Fixed', file);
  }
}

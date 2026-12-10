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

  let modified = false;

  // 1. Add SelectedItem?: any; to Props interface
  // Find interface <Name>SelectProps {
  const interfaceRegex = /interface\s+\w+SelectProps\s*{([^}]+)}/;
  const interfaceMatch = content.match(interfaceRegex);

  if (interfaceMatch && !interfaceMatch[1].includes('SelectedItem?:')) {
    content = content.replace(interfaceRegex, (match, inner) => {
      // Find the last property before closing brace and append SelectedItem?: any;
      return match.replace(inner, inner.replace(/\s*$/, '\n  SelectedItem?: any;\n'));
    });
    modified = true;
  } else if (!interfaceMatch) {
      console.log('No interface found in ' + file);
  }

  // 2. Add SelectedItem to destructured props
  // Find const <Name>Select: React.FC<<Name>SelectProps> = ({ ... }) => {
  const destructureRegex = /(const\s+\w+Select(?:\s*:\s*React\.FC<\w+SelectProps>)?\s*=\s*\(\{\s*)([^}]+)(\}\)\s*=>\s*{)/;
  const destructureMatch = content.match(destructureRegex);

  if (destructureMatch && !destructureMatch[2].includes('SelectedItem')) {
    content = content.replace(destructureRegex, (match, start, inner, end) => {
      return start + inner.replace(/\s*$/, ',\n  SelectedItem\n') + end;
    });
    modified = true;
  }

  // 3. Add SelectedItem={SelectedItem} to InfiniteScrollSelect
  // Find <InfiniteScrollSelect<...> ... />
  const infiniteScrollRegex = /(<InfiniteScrollSelect(?:<[^>]+>)?[\s\S]*?)(\/?>)/g;
  content = content.replace(infiniteScrollRegex, (match, prefix, suffix) => {
      if (match.includes('SelectedItem=')) {
          return match;
      }
      return prefix + '  SelectedItem={SelectedItem}\n    ' + suffix;
  });

  if (modified) {
    fs.writeFileSync(filePath, content, 'utf-8');
    modifiedCount++;
    console.log(`Updated ${file}`);
  }
}

console.log(`Modified ${modifiedCount} files.`);

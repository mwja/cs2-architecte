// Gameface module typings copied from Road Builder (https://github.com/JadHajjar/RoadBuilder-CSII, MIT, (c) 2024 JadHajjar);
// see THIRD_PARTY_NOTICES.md. Only change: duplicated 'export export' keywords collapsed.
import * as React from 'react';

declare module 'react' {
    interface HTMLAttributes<T> extends React.AriaAttributes, React.DOMAttributes<T> {
      // extends React's HTMLAttributes
      cohinline?: string;
    }
}